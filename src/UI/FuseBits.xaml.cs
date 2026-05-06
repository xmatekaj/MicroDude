using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MicroDude.Core;
using MicroDude.Models;
using MicroDude.Parsers;

namespace MicroDude.UI
{
    public partial class FuseBitsWindow : Window
    {
        private readonly ProgrammingStateService _programmingState;
        private readonly AvrDudeWrapper _avrDudeWrapper;
        private bool _isUpdatingUI;

        // Manual tab: register key → list of bit checkboxes
        private readonly Dictionary<string, List<CheckBox>> _manualCheckboxes =
            new Dictionary<string, List<CheckBox>>();

        // Manual tab: register key → hex TextBox
        private readonly Dictionary<string, TextBox> _fuseValueBoxes =
            new Dictionary<string, TextBox>();

        // Feature tab: all generated controls with their context
        private readonly List<FeatureControlInfo> _featureControls =
            new List<FeatureControlInfo>();

        // ─── Inner types ──────────────────────────────────────────────────────

        private class FeatureControlTag
        {
            public string RegisterKey; // normalized lowercase
            public Bitfield Bitfield;
        }

        private class FeatureControlInfo
        {
            public string RegisterKey;
            public Bitfield Bitfield;
            public Control Control; // ComboBox or CheckBox
        }

        // ─── Constructor ──────────────────────────────────────────────────────

        public FuseBitsWindow()
        {
            InitializeComponent();
            _programmingState = ProgrammingStateService.Instance;

            string dir = System.IO.Path.GetDirectoryName(GetType().Assembly.Location);
            _avrDudeWrapper = new AvrDudeWrapper(
                System.IO.Path.Combine(dir, "AvrDude", "avrdude.exe"),
                System.IO.Path.Combine(dir, "AvrDude", "avrdude.conf"));

            InitializeFuseControls();
        }

        // ─── Initialization ───────────────────────────────────────────────────

        private void InitializeFuseControls()
        {
            try
            {
                var mcu = _programmingState.CurrentMicrocontroller;
                if (mcu == null || mcu.FuseRegisters == null || mcu.FuseRegisters.Count == 0)
                {
                    ShowNoMcuPlaceholder();
                    return;
                }

                _manualCheckboxes.Clear();
                _fuseValueBoxes.Clear();
                _featureControls.Clear();

                var keys = new List<string>();
                var regMap = new Dictionary<string, FuseRegister>();

                for (int i = 0; i < mcu.FuseRegisters.Count; i++)
                {
                    var reg = mcu.FuseRegisters[i];
                    string key = NormalizeRegisterName(reg.Name, i);
                    if (key == null) continue;

                    keys.Add(key);
                    regMap[key] = reg;
                    SetupFeatureTab(reg, key, mcu);
                }

                SetupManualGrid(keys, regMap);
            }
            catch (Exception ex)
            {
                Logger.Log($"InitializeFuseControls error: {ex.Message}");
                MessageBox.Show($"Error initializing fuse controls: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowNoMcuPlaceholder()
        {
            string msg = "No microcontroller selected.\nClick \"Read Fuses\" to auto-detect from connected device.";

            ManualBitsGrid.Children.Clear();
            ManualBitsGrid.RowDefinitions.Clear();
            ManualBitsGrid.ColumnDefinitions.Clear();
            ManualBitsGrid.Children.Add(new TextBlock
            {
                Text = msg,
                Style = (Style)FindResource("RegisterDescStyle"),
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20)
            });

            foreach (string key in new[] { "low", "high", "extended" })
            {
                var fp = GetFeaturePanel(key);
                if (fp == null) continue;
                fp.Children.Clear();
                fp.Children.Add(new TextBlock
                {
                    Text = msg,
                    Style = (Style)FindResource("RegisterDescStyle"),
                    TextAlignment = TextAlignment.Center
                });
            }
        }

        // Builds a unified Grid for all fuse registers side-by-side with aligned rows.
        // Column 0 = bit numbers, columns 1..N = one fuse register each.
        private void SetupManualGrid(List<string> keys, Dictionary<string, FuseRegister> regMap)
        {
            ManualBitsGrid.Children.Clear();
            ManualBitsGrid.RowDefinitions.Clear();
            ManualBitsGrid.ColumnDefinitions.Clear();

            if (keys.Count == 0) return;

            // Column 0: bit numbers (auto width)
            ManualBitsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // Columns 1..N: one per register
            for (int c = 0; c < keys.Count; c++)
                ManualBitsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Row 0: header
            ManualBitsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            ManualBitsGrid.Children.Add(CreateHeaderCell("#", 0, 0, isLastCol: false));
            for (int c = 0; c < keys.Count; c++)
            {
                string key = keys[c];
                FuseRegister reg;
                string title = (regMap.TryGetValue(key, out reg) && !string.IsNullOrEmpty(reg.Caption))
                    ? reg.Caption
                    : GetNiceKeyName(key);
                ManualBitsGrid.Children.Add(CreateHeaderCell(title, 0, c + 1, isLastCol: c == keys.Count - 1));
            }

            // Initialize checkbox lists before filling rows
            foreach (var key in keys)
                _manualCheckboxes[key] = new List<CheckBox>();

            // Rows 1..8: bits 7 down to 0 — Star so they fill the available height evenly
            for (int bit = 7; bit >= 0; bit--)
            {
                int row = 8 - bit; // bit 7 → row 1, bit 0 → row 8
                bool isLastRow = (bit == 0);
                ManualBitsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                // Bit number cell
                var bitCell = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF5)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                    BorderThickness = new Thickness(0, 0, 1, isLastRow ? 0 : 1),
                    Child = new TextBlock
                    {
                        Text = bit.ToString(),
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x55)),
                        Margin = new Thickness(8, 0, 8, 0)
                    }
                };
                Grid.SetRow(bitCell, row);
                Grid.SetColumn(bitCell, 0);
                ManualBitsGrid.Children.Add(bitCell);

                // One bit item per register column
                for (int c = 0; c < keys.Count; c++)
                {
                    string key = keys[c];
                    FuseRegister reg;
                    Bitfield bitfield = null;
                    if (regMap.TryGetValue(key, out reg))
                        bitfield = reg.Bitfields.FirstOrDefault(b => (b.Mask & (1 << bit)) != 0);

                    UIElement item = BuildManualBitItem(
                        bit, bitfield, key, _manualCheckboxes[key],
                        isLastCol: c == keys.Count - 1,
                        isLastRow: isLastRow);
                    Grid.SetRow(item, row);
                    Grid.SetColumn(item, c + 1);
                    ManualBitsGrid.Children.Add(item);
                }
            }

            // Wire up hex textboxes
            foreach (var key in keys)
            {
                var tb = GetFuseValueBox(key);
                if (tb == null) continue;
                tb.Tag = key;
                tb.Text = "FF";
                tb.TextChanged -= FuseValue_TextChanged;
                tb.TextChanged += FuseValue_TextChanged;
                _fuseValueBoxes[key] = tb;
            }
        }

        private UIElement CreateHeaderCell(string text, int row, int col, bool isLastCol)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xEF)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(0, 0, isLastCol ? 0 : 1, 1),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)),
                    Padding = new Thickness(4, 5, 4, 5)
                }
            };
            Grid.SetRow(border, row);
            Grid.SetColumn(border, col);
            return border;
        }

        private static string GetNiceKeyName(string key)
        {
            switch (key)
            {
                case "low":      return "Low Fuse";
                case "high":     return "High Fuse";
                case "extended": return "Extended Fuse";
                default:         return key;
            }
        }

        private UIElement BuildManualBitItem(int bit, Bitfield bitfield, string key,
            List<CheckBox> checkboxes, bool isLastCol = false, bool isLastRow = false)
        {
            bool isSingleBit = bitfield != null && CountBitsInMask(bitfield.Mask) == 1;

            string name;
            string description = null;
            if (bitfield == null)
            {
                name = $"Bit {bit}";
            }
            else if (isSingleBit)
            {
                name = bitfield.Name;
                if (!string.IsNullOrEmpty(bitfield.Caption) && bitfield.Caption != bitfield.Name)
                    description = bitfield.Caption;
            }
            else
            {
                name = $"{bitfield.Name}  [bit {bit}]";
            }

            var cb = new CheckBox
            {
                Tag = new ManualBitTag { RegisterKey = key, Bit = bit },
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0),
                ToolTip = bitfield != null ? $"mask: 0x{bitfield.Mask:X2}" : $"Bit {bit}"
            };
            cb.Content = new TextBlock
            {
                Text = name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            cb.Checked += ManualCheckBox_Changed;
            cb.Unchecked += ManualCheckBox_Changed;
            checkboxes.Add(cb);

            var stack = new StackPanel();
            stack.Children.Add(cb);

            if (!string.IsNullOrWhiteSpace(description))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                    Margin = new Thickness(20, 1, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            return new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
                BorderThickness = new Thickness(0, 0, isLastCol ? 0 : 1, isLastRow ? 0 : 1),
                Padding = new Thickness(6, 5, 6, 5),
                Child = stack
            };
        }

        private void SetupFeatureTab(FuseRegister reg, string key, Microcontroller mcu)
        {
            var panel = GetFeaturePanel(key);
            if (panel == null) return;

            var groupBox = GetFeatureGroupBox(key);
            if (groupBox != null && !string.IsNullOrWhiteSpace(reg.Caption))
                groupBox.Header = reg.Caption;

            panel.Children.Clear();

            if (reg.Bitfields == null || reg.Bitfields.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "No bitfield definitions available.",
                    Style = (Style)FindResource("RegisterDescStyle")
                });
                return;
            }

            // Order bitfields from highest bit to lowest
            var ordered = reg.Bitfields
                .OrderByDescending(b => GetHighestBit(b.Mask))
                .ToList();

            foreach (var bitfield in ordered)
            {
                ValueGroup vg = null;
                if (!string.IsNullOrEmpty(bitfield.ValueGroupName))
                    mcu.ValueGroups.TryGetValue(bitfield.ValueGroupName, out vg);

                var tag = new FeatureControlTag { RegisterKey = key, Bitfield = bitfield };
                panel.Children.Add(vg != null && vg.Values.Count > 0
                    ? BuildFeatureComboItem(bitfield, vg, tag)
                    : BuildFeatureCheckBoxItem(bitfield, tag));
            }
        }

        // ─── Feature tab item builders ────────────────────────────────────────

        private UIElement BuildFeatureComboItem(Bitfield bitfield, ValueGroup vg, FeatureControlTag tag)
        {
            var border = new Border { Style = (Style)FindResource("FeatureItemBorderStyle") };
            var stack = new StackPanel();

            stack.Children.Add(new TextBlock
            {
                Text = bitfield.Caption ?? bitfield.Name,
                Style = (Style)FindResource("FeatureBitfieldLabelStyle")
            });

            var combo = new ComboBox
            {
                Tag = tag,
                Style = (Style)FindResource("FeatureComboStyle")
            };

            foreach (var val in vg.Values.OrderBy(v => v.Value))
            {
                combo.Items.Add(new ComboBoxItem
                {
                    Content = val.Caption ?? val.Name,
                    Tag = val.Value,
                    ToolTip = $"Value: 0x{val.Value:X2}"
                });
            }

            combo.SelectionChanged += FeatureCombo_SelectionChanged;
            stack.Children.Add(combo);
            border.Child = stack;

            _featureControls.Add(new FeatureControlInfo
            {
                RegisterKey = tag.RegisterKey,
                Bitfield = bitfield,
                Control = combo
            });

            return border;
        }

        private UIElement BuildFeatureCheckBoxItem(Bitfield bitfield, FeatureControlTag tag)
        {
            var border = new Border { Style = (Style)FindResource("FeatureItemBorderStyle") };

            var cb = new CheckBox
            {
                Content = bitfield.Caption ?? bitfield.Name,
                Tag = tag,
                Style = (Style)FindResource("FeatureCheckBoxStyle"),
                ToolTip = $"Mask: 0x{bitfield.Mask:X2}"
            };
            cb.Checked += FeatureCheckBox_Changed;
            cb.Unchecked += FeatureCheckBox_Changed;

            border.Child = cb;

            _featureControls.Add(new FeatureControlInfo
            {
                RegisterKey = tag.RegisterKey,
                Bitfield = bitfield,
                Control = cb
            });

            return border;
        }

        // ─── Event handlers ───────────────────────────────────────────────────

        private void FeatureCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var combo = (ComboBox)sender;
            if (combo.SelectedItem == null) return;

            var tag = (FeatureControlTag)combo.Tag;
            byte fieldValue = (byte)((ComboBoxItem)combo.SelectedItem).Tag;
            byte current = GetCurrentRegisterValue(tag.RegisterKey);
            ApplyRegisterValue(tag.RegisterKey,
                InsertBitfieldValue(current, tag.Bitfield.Mask, fieldValue));
        }

        private void FeatureCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var cb = (CheckBox)sender;
            var tag = (FeatureControlTag)cb.Tag;

            byte current = GetCurrentRegisterValue(tag.RegisterKey);
            byte fieldValue = cb.IsChecked == true ? (byte)1 : (byte)0;
            ApplyRegisterValue(tag.RegisterKey,
                InsertBitfieldValue(current, tag.Bitfield.Mask, fieldValue));
        }

        private void ManualCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var cb = (CheckBox)sender;
            var tag = (ManualBitTag)cb.Tag;

            byte current = GetCurrentRegisterValue(tag.RegisterKey);
            if (cb.IsChecked == true)
                current |= (byte)(1 << tag.Bit);
            else
                current &= (byte)~(1 << tag.Bit);

            ApplyRegisterValue(tag.RegisterKey, current);
        }

        private void FuseValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var tb = (TextBox)sender;
            string key = tb.Tag as string;
            if (key == null) return;

            byte value;
            if (byte.TryParse(tb.Text, NumberStyles.HexNumber, null, out value))
                ApplyRegisterValue(key, value);
        }

        // ─── Central update ───────────────────────────────────────────────────

        private void ApplyRegisterValue(string key, byte value)
        {
            _isUpdatingUI = true;
            try
            {
                // Update hex TextBox
                TextBox tb;
                if (_fuseValueBoxes.TryGetValue(key, out tb))
                    tb.Text = value.ToString("X2");

                // Update manual bit checkboxes
                List<CheckBox> boxes;
                if (_manualCheckboxes.TryGetValue(key, out boxes))
                {
                    foreach (var cb in boxes)
                    {
                        var t = (ManualBitTag)cb.Tag;
                        cb.IsChecked = (value & (1 << t.Bit)) != 0;
                    }
                }

                // Update feature controls
                foreach (var info in _featureControls.Where(c => c.RegisterKey == key))
                {
                    byte fieldVal = ExtractBitfieldValue(value, info.Bitfield.Mask);

                    var combo = info.Control as ComboBox;
                    if (combo != null)
                    {
                        combo.SelectedIndex = -1;
                        for (int i = 0; i < combo.Items.Count; i++)
                        {
                            if ((byte)((ComboBoxItem)combo.Items[i]).Tag == fieldVal)
                            {
                                combo.SelectedIndex = i;
                                break;
                            }
                        }
                        continue;
                    }
                    var fcb = info.Control as CheckBox;
                    if (fcb != null)
                        fcb.IsChecked = fieldVal != 0;
                }
            }
            finally
            {
                _isUpdatingUI = false;
            }
            UpdateFuseStatusLabel(key);
        }

        private void UpdateFuseStatusLabel(string key)
        {
            TextBox tb;
            if (!_fuseValueBoxes.TryGetValue(key, out tb)) return;
            string text = "0x" + tb.Text.PadLeft(2, '0').ToUpperInvariant();
            switch (key)
            {
                case "low":
                    if (StatusLow != null) StatusLow.Text = "Low: " + text;
                    break;
                case "high":
                    if (StatusHigh != null) StatusHigh.Text = "High: " + text;
                    break;
                case "extended":
                    if (StatusExtended != null) StatusExtended.Text = "Ext: " + text;
                    break;
            }
        }

        // ─── Read / Write ─────────────────────────────────────────────────────

        private void ReadCurrentValues()
        {
            try
            {
                // When no MCU is selected (no project), try to detect it from the connected device first.
                if (_programmingState.CurrentMicrocontroller == null)
                {
                    if (!TryDetectAndApplyMcu())
                        return;
                }

                if (!_programmingState.IsReadyToProgram())
                {
                    MessageBox.Show("Device or programmer not ready.", "Warning",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var p = _programmingState.GetProgrammingParameters();
                var result = _avrDudeWrapper.ReadFuses(p.DeviceName, p.ProgrammerName, p.Port);

                if (result.Success)
                {
                    OutputPaneHandler.PrintTextToOutputPane("Fuses read successfully");
                    ParseAndApplyFuseOutput(result.Output + "\n" + result.Error);
                }
                else
                {
                    string hint = AvrDudeOutputParser.DetectKnownError(result.Error);
                    OutputPaneHandler.PrintTextToOutputPane(hint ?? $"Failed to read fuses: {result.Error}");
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"Error reading fuses: {ex.Message}");
                MessageBox.Show($"Error reading fuses: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Runs avrdude signature detection, sets CurrentDevice in ProgrammingStateService,
        // then re-initializes the fuse controls. Returns true if MCU was successfully identified.
        private bool TryDetectAndApplyMcu()
        {
            var p = _programmingState.GetProgrammingParameters();
            if (string.IsNullOrEmpty(p.ProgrammerName))
            {
                MessageBox.Show(
                    "No programmer available.\nConnect a programmer or configure one in Settings.",
                    "Cannot Detect MCU", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            OutputPaneHandler.PrintTextToOutputPane("No MCU selected — running auto-detect...");
            var result = _avrDudeWrapper.GetSignature(p.ProgrammerName, p.Port);
            var mcu = AvrDudeOutputParser.ParseSignatureOutput(result);

            if (mcu == null)
            {
                MessageBox.Show(
                    "Could not detect microcontroller.\nCheck the MicroDude output pane for details.",
                    "Detection Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            // Use Description ("ATmega328P") not Id ("m328p") — ATDF files are indexed by description.
            _programmingState.CurrentDevice = mcu.Description;
            InitializeFuseControls();
            return _programmingState.CurrentMicrocontroller != null;
        }

        private void ParseAndApplyFuseOutput(string output)
        {
            Logger.Log($"Parsing fuse output: {output}");
            string[] order = { "low", "high", "extended" };
            int idx = 0;

            foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (idx >= order.Length) break;
                string t = line.Trim();
                byte val;
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                    byte.TryParse(t.Substring(2), NumberStyles.HexNumber, null, out val))
                {
                    ApplyRegisterValue(order[idx], val);
                    idx++;
                }
            }
        }

        private void ReadFuses_Click(object sender, RoutedEventArgs e) => ReadCurrentValues();

        private void WriteFuses_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_programmingState.IsReadyToProgram())
                {
                    MessageBox.Show("Device or programmer not ready.", "Warning",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                TextBox t1, t2, t3;
                string low      = _fuseValueBoxes.TryGetValue("low",      out t1) ? $"0x{t1.Text}" : null;
                string high     = _fuseValueBoxes.TryGetValue("high",     out t2) ? $"0x{t2.Text}" : null;
                string extended = _fuseValueBoxes.TryGetValue("extended", out t3) ? $"0x{t3.Text}" : null;

                var p = _programmingState.GetProgrammingParameters();
                var result = _avrDudeWrapper.WriteFuses(
                    p.DeviceName, p.ProgrammerName, p.Port, low, high, extended);

                if (result.Success)
                    OutputPaneHandler.PrintTextToOutputPane("Fuses written successfully");
                else
                {
                    string hint = AvrDudeOutputParser.DetectKnownError(result.Error);
                    OutputPaneHandler.PrintTextToOutputPane(hint ?? $"Failed to write fuses: {result.Error}");
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"Error writing fuses: {ex.Message}");
                MessageBox.Show($"Error writing fuses: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ─── Panel / control lookups ──────────────────────────────────────────

        private StackPanel GetFeaturePanel(string key)
        {
            switch (key)
            {
                case "low":      return FeatureLowPanel;
                case "high":     return FeatureHighPanel;
                case "extended": return FeatureExtendedPanel;
                default:         return null;
            }
        }

        private TextBox GetFuseValueBox(string key)
        {
            switch (key)
            {
                case "low":      return LowFuseValue;
                case "high":     return HighFuseValue;
                case "extended": return ExtendedFuseValue;
                default:         return null;
            }
        }

        private GroupBox GetFeatureGroupBox(string key)
        {
            switch (key)
            {
                case "low":      return FeatureLowGroup;
                case "high":     return FeatureHighGroup;
                case "extended": return FeatureExtendedGroup;
                default:         return null;
            }
        }

        // ─── Helpers ──────────────────────────────────────────────────────────

        private byte GetCurrentRegisterValue(string key)
        {
            TextBox tb;
            byte val;
            if (_fuseValueBoxes.TryGetValue(key, out tb) &&
                byte.TryParse(tb.Text, NumberStyles.HexNumber, null, out val))
                return val;
            return 0;
        }

        // Normalize ATDF register names to "low"/"high"/"extended".
        // Many AVR devices use LOW/HIGH/EXTENDED, some use BYTE0/BYTE1/BYTE2.
        private static string NormalizeRegisterName(string name, int index)
        {
            switch ((name ?? "").ToUpper())
            {
                case "LOW":       case "BYTE0": case "FUSEBYTE0": case "FUSE0": return "low";
                case "HIGH":      case "BYTE1": case "FUSEBYTE1": case "FUSE1": return "high";
                case "EXTENDED":  case "EXT":
                case "BYTE2":     case "FUSEBYTE2": case "FUSE2": return "extended";
                default:
                    switch (index)
                    {
                        case 0: return "low";
                        case 1: return "high";
                        case 2: return "extended";
                        default: return null;
                    }
            }
        }

        private static int CountBitsInMask(byte mask)
        {
            int count = 0;
            for (int i = 0; i < 8; i++)
                if ((mask & (1 << i)) != 0) count++;
            return count;
        }

        private static int GetHighestBit(byte mask)
        {
            for (int i = 7; i >= 0; i--)
                if ((mask & (1 << i)) != 0) return i;
            return -1;
        }

        private static int GetMaskShift(byte mask)
        {
            for (int i = 0; i < 8; i++)
                if ((mask & (1 << i)) != 0) return i;
            return 0;
        }

        private static byte ExtractBitfieldValue(byte regValue, byte mask)
            => (byte)((regValue & mask) >> GetMaskShift(mask));

        private static byte InsertBitfieldValue(byte regValue, byte mask, byte fieldValue)
        {
            int shift = GetMaskShift(mask);
            return (byte)((regValue & ~mask) | ((fieldValue << shift) & mask));
        }

        // ─── Inner tag type ───────────────────────────────────────────────────

        private class ManualBitTag
        {
            public string RegisterKey;
            public int Bit;
        }
    }
}

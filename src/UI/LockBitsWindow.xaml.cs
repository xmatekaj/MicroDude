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
    public partial class LockBitsWindow : Window
    {
        private readonly ProgrammingStateService _programmingState;
        private readonly AvrDudeWrapper _avrDudeWrapper;
        private bool _isUpdatingUI;

        // Manual tab: bit checkboxes (bit index = Tag)
        private List<CheckBox> _manualCheckboxes = new List<CheckBox>();

        // Manual tab: hex TextBox
        private TextBox _lockValueBox;

        // Feature tab: generated controls with bitfield context
        private readonly List<LockControlInfo> _lockControls = new List<LockControlInfo>();

        // ─── Inner types ──────────────────────────────────────────────────────

        private class LockControlTag
        {
            public Bitfield Bitfield;
        }

        private class LockControlInfo
        {
            public Bitfield Bitfield;
            public Control Control;
        }

        // ─── Constructor ──────────────────────────────────────────────────────

        public LockBitsWindow()
        {
            InitializeComponent();
            _programmingState = ProgrammingStateService.Instance;

            string dir = System.IO.Path.GetDirectoryName(GetType().Assembly.Location);
            _avrDudeWrapper = new AvrDudeWrapper(
                System.IO.Path.Combine(dir, "AvrDude", "avrdude.exe"),
                System.IO.Path.Combine(dir, "AvrDude", "avrdude.conf"));

            InitializeLockControls();
        }

        // ─── Initialization ───────────────────────────────────────────────────

        private void InitializeLockControls()
        {
            try
            {
                var mcu = _programmingState.CurrentMicrocontroller;
                if (mcu == null || mcu.LockbitRegisters == null || mcu.LockbitRegisters.Count == 0)
                {
                    ShowNoMcuPlaceholder();
                    return;
                }

                _manualCheckboxes.Clear();
                _lockControls.Clear();

                // Use the first lockbit register (all AVRs have exactly one)
                var reg = mcu.LockbitRegisters[0];
                SetupFeaturePanel(reg, mcu);
                SetupManualGrid(reg);
            }
            catch (Exception ex)
            {
                Logger.Log($"InitializeLockControls error: {ex.Message}");
                MessageBox.Show($"Error initializing lock bit controls: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowNoMcuPlaceholder()
        {
            string msg = "No microcontroller selected.\nClick \"Read\" to auto-detect from connected device.";

            ManualBitsGrid.Children.Clear();
            ManualBitsGrid.RowDefinitions.Clear();
            ManualBitsGrid.ColumnDefinitions.Clear();
            var tb1 = new TextBlock
            {
                Text = msg,
                FontSize = 11,
                FontStyle = FontStyles.Italic,
                Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20)
            };
            ManualBitsGrid.Children.Add(tb1);

            FeaturePanel.Children.Clear();
            FeaturePanel.Children.Add(new TextBlock
            {
                Text = msg,
                FontSize = 11,
                FontStyle = FontStyles.Italic,
                Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(20)
            });
        }

        private void SetupFeaturePanel(LockbitRegister reg, Microcontroller mcu)
        {
            FeaturePanel.Children.Clear();

            if (reg.Bitfields == null || reg.Bitfields.Count == 0)
            {
                FeaturePanel.Children.Add(new TextBlock
                {
                    Text = "No bitfield definitions available.",
                    FontSize = 11,
                    FontStyle = FontStyles.Italic,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            var ordered = reg.Bitfields
                .OrderByDescending(b => GetHighestBit(b.Mask))
                .ToList();

            foreach (var bitfield in ordered)
            {
                ValueGroup vg = null;
                if (!string.IsNullOrEmpty(bitfield.ValueGroupName))
                    mcu.ValueGroups.TryGetValue(bitfield.ValueGroupName, out vg);

                var tag = new LockControlTag { Bitfield = bitfield };
                FeaturePanel.Children.Add(vg != null && vg.Values.Count > 0
                    ? BuildFeatureComboItem(bitfield, vg, tag)
                    : BuildFeatureCheckBoxItem(bitfield, tag));
            }
        }

        private UIElement BuildFeatureComboItem(Bitfield bitfield, ValueGroup vg, LockControlTag tag)
        {
            var border = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(7, 5, 7, 5),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = bitfield.Caption ?? bitfield.Name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 2)
            });

            var combo = new ComboBox
            {
                Tag = tag,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch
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

            _lockControls.Add(new LockControlInfo { Bitfield = bitfield, Control = combo });
            return border;
        }

        private UIElement BuildFeatureCheckBoxItem(Bitfield bitfield, LockControlTag tag)
        {
            var border = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(7, 5, 7, 5),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var cb = new CheckBox
            {
                Content = bitfield.Caption ?? bitfield.Name,
                Tag = tag,
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0),
                ToolTip = $"Mask: 0x{bitfield.Mask:X2}"
            };
            cb.Checked += FeatureCheckBox_Changed;
            cb.Unchecked += FeatureCheckBox_Changed;

            border.Child = cb;
            _lockControls.Add(new LockControlInfo { Bitfield = bitfield, Control = cb });
            return border;
        }

        private void SetupManualGrid(LockbitRegister reg)
        {
            ManualBitsGrid.Children.Clear();
            ManualBitsGrid.RowDefinitions.Clear();
            ManualBitsGrid.ColumnDefinitions.Clear();

            // Column 0: bit numbers (auto), Column 1: bit items (*)
            ManualBitsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ManualBitsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Row 0: header
            ManualBitsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ManualBitsGrid.Children.Add(CreateHeaderCell("#", 0, 0, isLastCol: false));
            string caption = !string.IsNullOrEmpty(reg.Caption) ? reg.Caption : reg.Name;
            ManualBitsGrid.Children.Add(CreateHeaderCell(caption, 0, 1, isLastCol: true));

            _manualCheckboxes = new List<CheckBox>();

            // Rows 1–8: bits 7 down to 0 — Star so they fill the available height evenly
            for (int bit = 7; bit >= 0; bit--)
            {
                int row = 8 - bit;
                bool isLastRow = bit == 0;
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

                Bitfield bitfield = reg.Bitfields != null
                    ? reg.Bitfields.FirstOrDefault(b => (b.Mask & (1 << bit)) != 0)
                    : null;

                var item = BuildManualBitItem(bit, bitfield, _manualCheckboxes, isLastRow);
                Grid.SetRow(item, row);
                Grid.SetColumn(item, 1);
                ManualBitsGrid.Children.Add(item);
            }

            // Wire up hex TextBox
            _lockValueBox = LockBitsValue;
            _lockValueBox.Tag = "lock";
            _lockValueBox.Text = "FF";
            _lockValueBox.TextChanged -= LockValue_TextChanged;
            _lockValueBox.TextChanged += LockValue_TextChanged;
        }

        private UIElement BuildManualBitItem(int bit, Bitfield bitfield,
            List<CheckBox> checkboxes, bool isLastRow)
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
                Tag = bit,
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
                BorderThickness = new Thickness(0, 0, 0, isLastRow ? 0 : 1),
                Padding = new Thickness(6, 5, 6, 5),
                Child = stack
            };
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

        // ─── Event handlers ───────────────────────────────────────────────────

        private void FeatureCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var combo = (ComboBox)sender;
            if (combo.SelectedItem == null) return;

            var tag = (LockControlTag)combo.Tag;
            byte fieldValue = (byte)((ComboBoxItem)combo.SelectedItem).Tag;
            ApplyLockValue(InsertBitfieldValue(GetCurrentLockValue(), tag.Bitfield.Mask, fieldValue));
        }

        private void FeatureCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var cb = (CheckBox)sender;
            var tag = (LockControlTag)cb.Tag;
            byte fieldValue = cb.IsChecked == true ? (byte)1 : (byte)0;
            ApplyLockValue(InsertBitfieldValue(GetCurrentLockValue(), tag.Bitfield.Mask, fieldValue));
        }

        private void ManualCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var cb = (CheckBox)sender;
            int bit = (int)cb.Tag;
            byte current = GetCurrentLockValue();
            if (cb.IsChecked == true)
                current |= (byte)(1 << bit);
            else
                current &= (byte)~(1 << bit);
            ApplyLockValue(current);
        }

        private void LockValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            var tb = (TextBox)sender;
            byte value;
            if (byte.TryParse(tb.Text, NumberStyles.HexNumber, null, out value))
                ApplyLockValue(value);
        }

        // ─── Central update ───────────────────────────────────────────────────

        private void ApplyLockValue(byte value)
        {
            _isUpdatingUI = true;
            try
            {
                if (_lockValueBox != null)
                    _lockValueBox.Text = value.ToString("X2");

                foreach (var cb in _manualCheckboxes)
                {
                    int bit = (int)cb.Tag;
                    cb.IsChecked = (value & (1 << bit)) != 0;
                }

                foreach (var info in _lockControls)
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

            if (StatusLock != null)
                StatusLock.Text = $"Lock: 0x{value:X2}";
        }

        // ─── Read / Write ─────────────────────────────────────────────────────

        private void Read_Click(object sender, RoutedEventArgs e)
        {
            try
            {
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
                var result = _avrDudeWrapper.ReadLockBits(p.DeviceName, p.ProgrammerName, p.Port);

                if (result.Success)
                {
                    string combined = (result.Output ?? "") + "\n" + (result.Error ?? "");
                    byte lockVal;
                    if (ParseLockBitsOutput(combined, out lockVal))
                    {
                        ApplyLockValue(lockVal);
                        OutputPaneHandler.PrintTextToOutputPane($"Lock bits read: 0x{lockVal:X2}");
                    }
                    else
                    {
                        OutputPaneHandler.PrintTextToOutputPane(
                            "Could not parse lock bits from avrdude output.\n" +
                            $"Output: {result.Output}\nError: {result.Error}");
                    }
                }
                else
                {
                    string hint = AvrDudeOutputParser.DetectKnownError(result.Error);
                    OutputPaneHandler.PrintTextToOutputPane(hint ?? $"Failed to read lock bits: {result.Error}");
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"Error reading lock bits: {ex.Message}");
                MessageBox.Show($"Error reading lock bits: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            try
            {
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

                byte value = GetCurrentLockValue();
                var p = _programmingState.GetProgrammingParameters();
                var result = _avrDudeWrapper.WriteLockBits(p.DeviceName, p.ProgrammerName, p.Port, $"0x{value:X2}");

                if (result.Success)
                    OutputPaneHandler.PrintTextToOutputPane($"Lock bits written: 0x{value:X2}");
                else
                {
                    string hint = AvrDudeOutputParser.DetectKnownError(result.Error);
                    OutputPaneHandler.PrintTextToOutputPane(hint ?? $"Failed to write lock bits: {result.Error}");
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"Error writing lock bits: {ex.Message}");
                MessageBox.Show($"Error writing lock bits: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SwitchToFuseBits_Click(object sender, RoutedEventArgs e)
        {
            new FuseBitsWindow().Show();
            Close();
        }

        // ─── MCU auto-detect ──────────────────────────────────────────────────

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

            _programmingState.CurrentDevice = mcu.Description;
            InitializeLockControls();
            return _programmingState.CurrentMicrocontroller != null;
        }

        // ─── Parsing ──────────────────────────────────────────────────────────

        private static bool ParseLockBitsOutput(string output, out byte value)
        {
            value = 0xFF;
            foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    if (byte.TryParse(t.Substring(2), NumberStyles.HexNumber, null, out value))
                        return true;
                }
            }
            return false;
        }

        // ─── Helpers ──────────────────────────────────────────────────────────

        private byte GetCurrentLockValue()
        {
            if (_lockValueBox == null) return 0xFF;
            byte val;
            if (byte.TryParse(_lockValueBox.Text, NumberStyles.HexNumber, null, out val))
                return val;
            return 0xFF;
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
    }
}

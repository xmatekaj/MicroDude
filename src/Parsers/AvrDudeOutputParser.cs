using MicroDude.Core;
using MicroDude.Models;
using System;

namespace MicroDude.Parsers
{
    class AvrDudeOutputParser
    {
        // Returns the detected Microcontroller (basic info from avrdude.conf), or null on failure.
        // Always prints an appropriate message to the output pane.
        internal static Microcontroller ParseSignatureOutput(AvrDudeResult result)
        {
            string combined = (result.Output ?? "") + "\n" + (result.Error ?? "");

            string knownError = DetectKnownError(combined);
            if (knownError != null)
            {
                OutputPaneHandler.PrintTextToOutputPane(knownError);
                return null;
            }

            string signature = result.Success
                ? ParseHelper.ExtractSignature(result.Output)
                : ParseHelper.ExtractSignature(result.Error);

            if (!string.IsNullOrEmpty(signature))
            {
                Microcontroller detectedMcu = ParseHelper.FindMicrocontrollerBySignature(signature);
                if (detectedMcu != null)
                {
                    OutputPaneHandler.PrintTextToOutputPane(
                        $"Detected microcontroller: {detectedMcu.Description} ({detectedMcu.Id})  Signature: {signature}");
                }
                else
                {
                    OutputPaneHandler.PrintTextToOutputPane(
                        $"Unknown microcontroller detected.  Signature: {signature}");
                }
                return detectedMcu;
            }
            else
            {
                OutputPaneHandler.PrintTextToOutputPane(
                    $"Cannot extract the signature from the output\n\n" +
                    $"Full command:\n{result.Command}\n\n" +
                    $"Full output:\n{result.Output}\n\n" +
                    $"Full error:\n{result.Error}");
                return null;
            }
        }

        // Returns a human-readable hint when avrdude output contains a recognisable
        // error pattern, or null if nothing specific was recognised.
        internal static string DetectKnownError(string output)
        {
            if (string.IsNullOrEmpty(output))
                return null;

            // ── USB / driver issues ──────────────────────────────────────────
            if (output.Contains("cannot find USB device") ||
                output.Contains("usbasp_open(): cannot find USB device") ||
                output.Contains("unable to open port usb") ||
                output.Contains("No device found for programmer"))
            {
                return
                    "USB driver not installed for this programmer.\n" +
                    "avrdude requires the libusb-win32 (or WinUSB) driver instead of\n" +
                    "the default Windows driver.\n\n" +
                    "Fix with Zadig (https://zadig.akeo.ie/):\n" +
                    "  1. Open Zadig → Options → List All Devices\n" +
                    "  2. Select the programmer (e.g. USBasp)\n" +
                    "  3. Choose driver: libusb-win32\n" +
                    "  4. Click Install / Replace Driver";
            }

            // ── Programmer not responding ────────────────────────────────────
            if (output.Contains("timeout communicating with programmer") ||
                output.Contains("programmer is not responding") ||
                output.Contains("STK500_2_ReceiveMessage(): timeout") ||
                output.Contains("stk500_recv(): programmer is not responding"))
            {
                return
                    "Programmer not responding.\n" +
                    "Check: correct COM port selected, cable connected, programmer powered.";
            }

            // ── MCU not responding / ISP issue ───────────────────────────────
            if (output.Contains("initialization failed, rc=-1") ||
                output.Contains("AVR device not responding"))
            {
                return
                    "Microcontroller not responding (initialization failed).\n" +
                    "Check: correct MCU selected in project, board powered, ISP cable connected properly.";
            }

            // ── Wrong MCU ────────────────────────────────────────────────────
            if (output.Contains("Expected signature for") ||
                output.Contains("invalid device signature"))
            {
                return
                    "Wrong microcontroller signature.\n" +
                    "The MCU configured in the project does not match the connected device.\n" +
                    "Verify the MCU selection in Project Properties.";
            }

            // ── Verification failure ─────────────────────────────────────────
            if (output.Contains("verification error, first mismatch at byte"))
            {
                return
                    "Flash verification failed.\n" +
                    "The written data does not match. Possible causes: unstable power supply,\n" +
                    "brown-out reset during write, or faulty flash memory.";
            }

            return null;
        }
    }
}

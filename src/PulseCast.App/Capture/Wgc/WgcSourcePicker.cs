using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Runtime.Versioning;
using Windows.Graphics.Capture;
using WinRT.Interop;

namespace PulseCast.App.Capture.Wgc;

/// <summary>
/// Interactive GraphicsCapturePicker. Maps null/cancel and access failures to explicit outcomes.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public static class WgcSourcePicker
{
    public static async Task<CaptureSourceSelection> PickAsync(IntPtr hwnd, CancellationToken cancellationToken = default)
    {
        if (!WgcCapability.IsSupported())
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Unsupported, null, null, WgcCapability.Describe());
        }

        if (hwnd == IntPtr.Zero)
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Denied, null, null, "Owner window handle is required for the capture picker.");
        }

        try
        {
            var picker = new GraphicsCapturePicker();
            InitializeWithWindow.Initialize(picker, hwnd);
            cancellationToken.ThrowIfCancellationRequested();
            var item = await picker.PickSingleItemAsync().AsTask(cancellationToken).ConfigureAwait(true);
            if (item is null)
            {
                return new CaptureSourceSelection(CaptureSelectionOutcome.Canceled, null, null, "User canceled capture source selection.");
            }

            var kind = item.DisplayName;
            // WinRT does not expose a stable HWND/monitor id from the picker item; DisplayName is the consent-bound label.
            return new CaptureSourceSelection(
                CaptureSelectionOutcome.Selected,
                item.DisplayName,
                "wgc-picker",
                $"Selected WGC source '{item.DisplayName}'.");
        }
        catch (OperationCanceledException)
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Canceled, null, null, "Capture picker canceled.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Denied, null, null, ex.Message);
        }
        catch (COMException ex) when ((uint)ex.HResult is 0x80070005 or 0x800704EC)
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Denied, null, null, ex.Message);
        }
        catch (Exception ex)
        {
            return new CaptureSourceSelection(CaptureSelectionOutcome.Denied, null, null, ex.Message);
        }
    }

    /// <summary>
    /// Picks a source and returns both the selection outcome and the live <see cref="GraphicsCaptureItem"/> when selected.
    /// </summary>
    public static async Task<(CaptureSourceSelection Selection, GraphicsCaptureItem? Item)> PickItemAsync(
        IntPtr hwnd,
        CancellationToken cancellationToken = default)
    {
        if (!WgcCapability.IsSupported())
        {
            return (new CaptureSourceSelection(CaptureSelectionOutcome.Unsupported, null, null, WgcCapability.Describe()), null);
        }

        try
        {
            var picker = new GraphicsCapturePicker();
            InitializeWithWindow.Initialize(picker, hwnd);
            var item = await picker.PickSingleItemAsync().AsTask(cancellationToken).ConfigureAwait(true);
            if (item is null)
            {
                return (new CaptureSourceSelection(CaptureSelectionOutcome.Canceled, null, null, "User canceled capture source selection."), null);
            }

            var selection = new CaptureSourceSelection(
                CaptureSelectionOutcome.Selected,
                item.DisplayName,
                "wgc-picker",
                $"Selected WGC source '{item.DisplayName}'.");
            return (selection, item);
        }
        catch (OperationCanceledException)
        {
            return (new CaptureSourceSelection(CaptureSelectionOutcome.Canceled, null, null, "Capture picker canceled."), null);
        }
        catch (Exception ex)
        {
            return (new CaptureSourceSelection(CaptureSelectionOutcome.Denied, null, null, ex.Message), null);
        }
    }
}

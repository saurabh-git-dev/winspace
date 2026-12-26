using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace WinSpace;

/// <summary>
/// Saves everything on the clipboard (all formats, so formatted text and images survive) and puts it back afterwards.
/// What WinSpace places on the clipboard is marked to stay out of Win+V history and cloud sync,
/// and the entry the app made when WinSpace pressed Ctrl+C for you is removed from history.
/// </summary>
internal sealed class ClipboardGuard
{
    private readonly List<(string Format, object Data)> _items = new();
    private readonly DateTimeOffset _started = DateTimeOffset.Now;

    public static ClipboardGuard Take()
    {
        var guard = new ClipboardGuard();
        try
        {
            var data = Clipboard.GetDataObject();
            if (data is null) return guard;
            foreach (var format in data.GetFormats(autoConvert: false))
            {
                try
                {
                    var value = data.GetData(format, autoConvert: false);
                    if (value is MemoryStream ms) value = new MemoryStream(ms.ToArray());
                    if (value is not null) guard._items.Add((format, value));
                }
                catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException or InvalidOperationException)
                {
                    // Some formats can't be read back (delayed rendering); skip them.
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        return guard;
    }

    /// <summary>Puts text on the clipboard for pasting, kept out of clipboard history.</summary>
    public static void SetPrivateText(string text) => Retry(() =>
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        MarkPrivate(data);
        Clipboard.SetDataObject(data, copy: true);
    });

    public void Restore()
    {
        try
        {
            if (_items.Count == 0)
            {
                Retry(Clipboard.Clear);
            }
            else
            {
                var data = new DataObject();
                foreach (var (format, value) in _items)
                {
                    try { data.SetData(format, value); }
                    catch (Exception e) when (e is COMException or ArgumentException) { }
                }
                MarkPrivate(data);
                Retry(() => Clipboard.SetDataObject(data, copy: true));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        _ = RemoveHistorySinceAsync(_started);
    }

    /// <summary>Formats Windows reads to keep content out of clipboard history and cloud clipboard.</summary>
    private static void MarkPrivate(DataObject data)
    {
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0 }));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
    }

    /// <summary>Removes Win+V history entries added since the fix started (the app's copy of your selection).</summary>
    private static async Task RemoveHistorySinceAsync(DateTimeOffset since)
    {
        try
        {
            await Task.Delay(150);
            if (!global::Windows.ApplicationModel.DataTransfer.Clipboard.IsHistoryEnabled()) return;
            var result = await global::Windows.ApplicationModel.DataTransfer.Clipboard.GetHistoryItemsAsync();
            if (result.Status != global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus.Success) return;
            foreach (var item in result.Items)
                if (item.Timestamp >= since.AddMilliseconds(-50))
                    global::Windows.ApplicationModel.DataTransfer.Clipboard.DeleteItemFromHistory(item);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void Retry(Action action)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                action();
                return;
            }
            catch (COMException) when (i < 5)
            {
                System.Threading.Thread.Sleep(30); // another app has the clipboard open
            }
        }
    }
}

using NetWasm.Browser;

namespace FuiCs.Testing;

public partial class RecordingFuiAbi
{
    private uint nextFileShare = 1;

    /// <summary>The browser files <see cref="HostGetStoredFile"/> answers with, by file id.</summary>
    public Dictionary<string, BrowserFile> StoredFiles { get; } = [];

    /// <summary>The tokens of the file shares <see cref="HostShareFile"/> made that are not disposed yet.</summary>
    public HashSet<string> ActiveFileShares { get; } = [];

    /// <inheritdoc/>
    public virtual bool HostTryCopyPersistedState(string nodeId, string kind, out uint version, out string payload)
    {
        Calls.Add(new AbiCall("fui_copy_persisted_state", [nodeId, kind]));
        version = default;
        payload = "";
        return false;
    }

    /// <inheritdoc/>
    public virtual float[] UiReadTextRangeRects(ulong handle, uint startOffset, uint endOffset)
    {
        Calls.Add(new AbiCall("ui_copy_text_range_rects", [handle, startOffset, endOffset]));
        return [];
    }

    /// <inheritdoc/>
    public virtual float[] UiReadCrossSelectionEndpointRects(ulong areaHandle)
    {
        Calls.Add(new AbiCall("ui_copy_cross_selection_endpoint_rects", [areaHandle]));
        return [];
    }

    /// <inheritdoc/>
    public virtual uint HostGetOffscreenCanvasToken(uint offscreenId)
    {
        Calls.Add(new AbiCall("fui_canvas_get_offscreen_ptr", [offscreenId]));
        return offscreenId;
    }

    /// <inheritdoc/>
    public virtual byte[] HostReadOffscreenPixels(uint offscreenId, uint width, uint height)
    {
        Calls.Add(new AbiCall("fui_canvas_read_offscreen_pixels", [offscreenId, width, height]));
        return new byte[width * height * 4];
    }

    /// <inheritdoc/>
    public virtual byte[] UiRenderNodeToRgba(ulong handle, uint width, uint height, float scale, float x, float y)
    {
        Calls.Add(new AbiCall("fui_render_node_to_rgba", [handle, width, height, scale, x, y]));
        return [];
    }

    /// <inheritdoc/>
    public virtual BrowserFile? HostGetStoredFile(string fileId)
    {
        Calls.Add(new AbiCall("fui_get_stored_file", [fileId]));
        return StoredFiles.GetValueOrDefault(fileId);
    }

    /// <inheritdoc/>
    public virtual IDisposable HostShareFile(BrowserFile file, out string token)
    {
        ArgumentNullException.ThrowIfNull(file);
        var shareToken = "file-share-" + nextFileShare++;
        Calls.Add(new AbiCall("fui_share_file", [file.Name, shareToken]));
        ActiveFileShares.Add(shareToken);
        token = shareToken;
        return new RecordedFileShare(ActiveFileShares, shareToken);
    }

    private sealed class RecordedFileShare(HashSet<string> active, string token) : IDisposable
    {
        public void Dispose() => active.Remove(token);
    }
}

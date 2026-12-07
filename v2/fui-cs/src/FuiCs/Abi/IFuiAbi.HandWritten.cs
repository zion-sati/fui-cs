using NetWasm.Browser;

namespace FuiCs;

// ABI members the generator cannot project: host functions that fill caller-sized buffers, whose browser
// implementations live in the hand-written fui_host_buffers JSImport module, and the browser files behind the host's
// file ids (the fui_host_files module, and NetWasm.Browser).
public partial interface IFuiAbi
{
    /// <summary>Reads the persisted text state for a node and kind; false when the host has none.</summary>
    bool HostTryCopyPersistedState(string nodeId, string kind, out uint version, out string payload);

    /// <summary>The rectangles a text range covers, four floats (x, y, width, height) per line; empty when none.</summary>
    float[] UiReadTextRangeRects(ulong handle, uint startOffset, uint endOffset);

    /// <summary>
    /// The start and end endpoint rectangles of a selection area's cross-node selection, eight floats; empty when the
    /// area has none.
    /// </summary>
    float[] UiReadCrossSelectionEndpointRects(ulong areaHandle);

    /// <summary>The canvas token that draws onto an offscreen canvas.</summary>
    uint HostGetOffscreenCanvasToken(uint offscreenId);

    /// <summary>An offscreen canvas's RGBA pixels, width × height × 4 bytes.</summary>
    byte[] HostReadOffscreenPixels(uint offscreenId, uint width, uint height);

    /// <summary>A built node rendered into width × height RGBA pixels; empty when the host cannot render it.</summary>
    byte[] UiRenderNodeToRgba(ulong handle, uint width, uint height, float scale, float x, float y);

    /// <summary>
    /// The browser file behind a file id the host gave the app (a picked file, or a file dropped on the canvas), or
    /// null for an id that names no file. Each call returns a new <see cref="BrowserFile"/>, which the caller disposes.
    /// </summary>
    BrowserFile? HostGetStoredFile(string fileId);

    /// <summary>
    /// Offers a browser file to the app's workers until the returned share is disposed; a worker receives it with
    /// <paramref name="token"/>.
    /// </summary>
    IDisposable HostShareFile(BrowserFile file, out string token);
}

using NetWasm.Browser;

namespace FuiCs;

/// <summary>How the host saved a file.</summary>
public enum FileSaveMode
{
    /// <summary>The browser downloaded it.</summary>
    Download = 1,

    /// <summary>The user chose where, in the browser's save picker.</summary>
    NativePicker = 2,
}

/// <summary>What the browser's file support offers.</summary>
public sealed class FileCapabilities
{
    private const uint Open = 1u << 0;
    private const uint Read = 1u << 1;
    private const uint Save = 1u << 2;
    private const uint ChunkedRead = 1u << 3;
    private const uint ChunkedWrite = 1u << 4;
    private const uint NativeSavePicker = 1u << 5;
    private const uint ProcessWorkerSave = 1u << 6;

    internal FileCapabilities(uint bits)
    {
        CanPickOpen = (bits & Open) != 0;
        CanRead = (bits & Read) != 0;
        CanSave = (bits & Save) != 0;
        CanReadChunks = (bits & ChunkedRead) != 0;
        CanWriteChunks = (bits & ChunkedWrite) != 0;
        CanUseNativeSavePicker = (bits & NativeSavePicker) != 0;
        CanProcessInWorkerToPickedFile = (bits & ProcessWorkerSave) != 0;
    }

    /// <summary>Whether <see cref="FileOpenRequest.PickAsync"/> can open the file picker.</summary>
    public bool CanPickOpen { get; }

    /// <summary>Whether picked and dropped files can be read.</summary>
    public bool CanRead { get; }

    /// <summary>Whether <see cref="FileSaveRequest"/> can save a file, by the save picker or as a download.</summary>
    public bool CanSave { get; }

    /// <summary>Whether a file can be read a chunk at a time, through <see cref="BrowserFile.OpenReadStream"/>.</summary>
    public bool CanReadChunks { get; }

    /// <summary>Whether <see cref="FileSaveRequest.CreateWriterAsync"/> can write a file a chunk at a time.</summary>
    public bool CanWriteChunks { get; }

    /// <summary>Whether the browser has a save picker (otherwise a save downloads the file).</summary>
    public bool CanUseNativeSavePicker { get; }

    /// <summary>Whether <see cref="FileWorkerProcessRequest.SaveToPickedFile"/> can write a worker's output to a file the user picks.</summary>
    public bool CanProcessInWorkerToPickedFile { get; }
}

/// <summary>A saved file: the name it was saved under, how, and its size.</summary>
public sealed record FileSaveResult(string FileName, FileSaveMode Mode, long WrittenBytes);

/// <summary>A chunk a <see cref="BrowserFileWriter"/> wrote: its size, and the writer's total so far.</summary>
public readonly record struct FileWriteProgress(long WrittenBytes, long TotalWrittenBytes);

/// <summary>
/// The browser's files: the file picker, saving, chunked writers, and processing a file in a worker. Picked and dropped
/// files are NetWasm.Browser's <see cref="BrowserFile"/>, which reads as a seekable stream; dispose each when done.
/// Pickers need a user gesture: call them from a click handler.
/// </summary>
public static class Files
{
    /// <summary>What the browser's file support offers.</summary>
    public static FileCapabilities Capabilities => new(Runtime.Abi.HostFileCapabilities());

    /// <summary>A request to pick files to open.</summary>
    public static FileOpenRequest Open() => new();

    /// <summary>A request to save a file.</summary>
    public static FileSaveRequest Save() => new();

    /// <summary>A request to process <paramref name="file"/> in a worker, writing the worker's output to a picked file.</summary>
    public static FileWorkerProcessRequest ProcessFileInWorker(BrowserFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new FileWorkerProcessRequest(file);
    }

    /// <summary>
    /// The picked or dropped file with the host's id <paramref name="id"/> (an <see cref="ExternalDropItemInfo.Id"/>),
    /// or null when no file has that id. Each call returns a new <see cref="BrowserFile"/>; dispose it when done.
    /// </summary>
    public static BrowserFile? TryGetFile(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Runtime.Abi.HostGetStoredFile(id);
    }
}

/// <summary>Picks files to open with the browser's file picker.</summary>
public sealed class FileOpenRequest
{
    /// <summary>The file types the picker offers, as an input's <c>accept</c> attribute (<c>.txt,image/*</c>); empty offers every file.</summary>
    public string Accept
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>Whether the user can pick more than one file.</summary>
    public bool Multiple { get; set; }

    /// <summary>Opens the picker and returns the files the user picked; dispose each when done.</summary>
    /// <exception cref="OperationCanceledException">The user closed the picker, or the token was cancelled first.</exception>
    /// <exception cref="IOException">The host could not open the picker.</exception>
    public Task<IReadOnlyList<BrowserFile>> PickAsync(CancellationToken cancellationToken = default) =>
        FileRequests.Pick(Accept, Multiple, cancellationToken);
}

/// <summary>
/// Saves a file: through the browser's save picker where there is one, otherwise as a download. A chunked writer
/// needs the save picker (<see cref="FileCapabilities.CanWriteChunks"/>).
/// </summary>
public sealed class FileSaveRequest
{
    /// <summary>The name the picker or download suggests; "export" with the extension, or "export.bin", when empty.</summary>
    public string SuggestedName
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>The file's media type (<c>text/plain</c>); empty leaves it to the browser.</summary>
    public string MimeType
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>An extension added to <see cref="SuggestedName"/> when it does not end with it (<c>.txt</c>).</summary>
    public string FileExtension
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>Saves <paramref name="text"/> as UTF-8.</summary>
    /// <exception cref="OperationCanceledException">The user closed the save picker, or the token was cancelled first.</exception>
    /// <exception cref="IOException">The host could not save the file.</exception>
    public Task<FileSaveResult> SaveTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FileRequests.SaveText(this, text, cancellationToken);
    }

    /// <summary>Saves <paramref name="bytes"/>.</summary>
    /// <exception cref="OperationCanceledException">The user closed the save picker, or the token was cancelled first.</exception>
    /// <exception cref="IOException">The host could not save the file.</exception>
    public Task<FileSaveResult> SaveBytesAsync(byte[] bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return FileRequests.SaveBytes(this, bytes, cancellationToken);
    }

    /// <summary>Opens the save picker and returns a writer for the file the user chose.</summary>
    /// <exception cref="OperationCanceledException">The user closed the save picker, or the token was cancelled first.</exception>
    /// <exception cref="IOException">The browser has no save picker, or the host could not open the file.</exception>
    public Task<BrowserFileWriter> CreateWriterAsync(CancellationToken cancellationToken = default) =>
        FileRequests.CreateWriter(this, cancellationToken);
}

/// <summary>Writes a file the user chose in the save picker a chunk at a time; <see cref="FinishAsync"/> commits it.</summary>
public sealed class BrowserFileWriter
{
    internal BrowserFileWriter(string writerId, string fileName, FileSaveMode mode)
    {
        WriterId = writerId;
        FileName = fileName;
        Mode = mode;
    }

    /// <summary>The name of the file being written.</summary>
    public string FileName { get; }

    /// <summary>How the file is saved.</summary>
    public FileSaveMode Mode { get; }

    internal string WriterId { get; }

    /// <summary>Appends <paramref name="text"/> as UTF-8.</summary>
    /// <exception cref="IOException">The host could not write, or the writer has finished.</exception>
    public Task<FileWriteProgress> WriteTextChunkAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FileRequests.WriteText(this, text, cancellationToken);
    }

    /// <summary>Appends <paramref name="bytes"/>.</summary>
    /// <exception cref="IOException">The host could not write, or the writer has finished.</exception>
    public Task<FileWriteProgress> WriteBytesChunkAsync(byte[] bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return FileRequests.WriteBytes(this, bytes, cancellationToken);
    }

    /// <summary>Commits the file once the writes before it have completed; the writer cannot write afterwards.</summary>
    /// <exception cref="IOException">The host could not commit the file, or the writer has finished.</exception>
    public Task<FileSaveResult> FinishAsync(CancellationToken cancellationToken = default) =>
        FileRequests.Finish(this, cancellationToken);
}

/// <summary>Fluent configuration for <see cref="FileOpenRequest"/> and <see cref="FileSaveRequest"/>.</summary>
public static class FileRequestExtensions
{
    extension(FileOpenRequest request)
    {
        /// <summary>Sets <see cref="FileOpenRequest.Accept"/>.</summary>
        public FileOpenRequest Accept(string accept)
        {
            request.Accept = accept;
            return request;
        }

        /// <summary>Sets <see cref="FileOpenRequest.Multiple"/>.</summary>
        public FileOpenRequest Multiple(bool multiple = true)
        {
            request.Multiple = multiple;
            return request;
        }
    }

    extension(FileSaveRequest request)
    {
        /// <summary>Sets <see cref="FileSaveRequest.SuggestedName"/>.</summary>
        public FileSaveRequest SuggestedName(string name)
        {
            request.SuggestedName = name;
            return request;
        }

        /// <summary>Sets <see cref="FileSaveRequest.MimeType"/>.</summary>
        public FileSaveRequest MimeType(string mimeType)
        {
            request.MimeType = mimeType;
            return request;
        }

        /// <summary>Sets <see cref="FileSaveRequest.FileExtension"/>.</summary>
        public FileSaveRequest FileExtension(string extension)
        {
            request.FileExtension = extension;
            return request;
        }
    }
}

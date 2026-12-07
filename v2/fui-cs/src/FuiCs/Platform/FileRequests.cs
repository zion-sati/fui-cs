using System.Text;

using FuiCs.Hosting;

using NetWasm.Browser;

namespace FuiCs;

/// <summary>
/// The file requests the host is running, each completed by its one file result: success, cancelled (the user closed a
/// picker) or failed, with a payload the request decodes.
/// </summary>
internal static class FileRequests
{
    private const uint StatusSuccess = 1;
    private const uint StatusCancelled = 2;

    private static readonly Dictionary<uint, PendingRequest> pending = [];
    private static uint nextRequestId = 1;

    static FileRequests()
    {
        HostEvents.FileResult = Complete;
        Application.Unmounting += CancelAll;
    }

    public static Task<IReadOnlyList<BrowserFile>> Pick(string accept, bool multiple, CancellationToken cancellationToken) =>
        Send<IReadOnlyList<BrowserFile>>((_, _, payload) => OpenPickedFiles(payload), requestId => Runtime.Abi.HostFilePick(requestId, accept, multiple), cancellationToken);

    public static Task<FileSaveResult> SaveText(FileSaveRequest request, string text, CancellationToken cancellationToken) =>
        Send(
            (writtenBytes, _, payload) => ReadSaveResult(writtenBytes, payload),
            requestId => Runtime.Abi.HostFileSaveText(requestId, request.SuggestedName, request.MimeType, request.FileExtension, text),
            cancellationToken);

    public static Task<FileSaveResult> SaveBytes(FileSaveRequest request, byte[] bytes, CancellationToken cancellationToken) =>
        Send(
            (writtenBytes, _, payload) => ReadSaveResult(writtenBytes, payload),
            requestId => Runtime.Abi.HostFileSaveBytes(requestId, request.SuggestedName, request.MimeType, request.FileExtension, bytes),
            cancellationToken);

    public static Task<BrowserFileWriter> CreateWriter(FileSaveRequest request, CancellationToken cancellationToken) =>
        Send(
            (_, _, payload) => ReadWriter(payload),
            requestId => Runtime.Abi.HostFileCreateWriter(requestId, request.SuggestedName, request.MimeType, request.FileExtension),
            cancellationToken);

    public static Task<FileWriteProgress> WriteText(BrowserFileWriter writer, string text, CancellationToken cancellationToken) =>
        Send(
            (writtenBytes, totalWrittenBytes, _) => new FileWriteProgress((long)writtenBytes, (long)totalWrittenBytes),
            requestId => Runtime.Abi.HostFileWriterWriteText(requestId, writer.WriterId, text),
            cancellationToken);

    public static Task<FileWriteProgress> WriteBytes(BrowserFileWriter writer, byte[] bytes, CancellationToken cancellationToken) =>
        Send(
            (writtenBytes, totalWrittenBytes, _) => new FileWriteProgress((long)writtenBytes, (long)totalWrittenBytes),
            requestId => Runtime.Abi.HostFileWriterWriteBytes(requestId, writer.WriterId, bytes),
            cancellationToken);

    public static Task<FileSaveResult> Finish(BrowserFileWriter writer, CancellationToken cancellationToken) =>
        Send(
            (writtenBytes, _, payload) => ReadSaveResult(writtenBytes, payload),
            requestId => Runtime.Abi.HostFileWriterFinish(requestId, writer.WriterId),
            cancellationToken);

    /// <summary>Abandons every request in flight; each awaiting task completes as cancelled.</summary>
    public static void CancelAll()
    {
        PendingRequest[] inFlight = [.. pending.Values];
        pending.Clear();
        foreach (var entry in inFlight)
        {
            entry.Cancellation.Dispose();
            entry.Abandon(CancellationToken.None);
        }
    }

    // The request is registered before the host is called, because a host that fails at once answers inside the call.
    private static Task<T> Send<T>(Func<double, double, byte[], T> decode, Action<uint> send, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requestId = nextRequestId++;
        var entry = new Pending<T>(decode);
        pending[requestId] = entry;
        if (cancellationToken.CanBeCanceled)
        {
            // The host's operation cannot be stopped; its result is dropped.
            entry.Cancellation = cancellationToken.Register(() =>
            {
                if (pending.Remove(requestId))
                {
                    entry.Abandon(cancellationToken);
                }
            });
        }
        send(requestId);
        return entry.Task;
    }

    private static void Complete(uint requestId, uint status, double first, double second, byte[] payload)
    {
        if (pending.Remove(requestId, out var entry))
        {
            entry.Complete(status, first, second, payload);
        }
    }

    /// <summary>The picked files: a count, then per file its id, size, modification time, name and media type.</summary>
    private static List<BrowserFile> OpenPickedFiles(byte[] payload)
    {
        var reader = new HostPayloadReader(payload);
        var count = reader.ReadUInt32();
        var files = new List<BrowserFile>();
        for (var index = 0u; index < count; ++index)
        {
            var id = reader.ReadText();
            reader.Skip(16);
            reader.SkipText();
            reader.SkipText();
            // The file itself carries its name, size and type.
            if (Runtime.Abi.HostGetStoredFile(id) is { } file)
            {
                files.Add(file);
            }
        }
        return files;
    }

    /// <summary>A saved file: its save mode, then its name.</summary>
    private static FileSaveResult ReadSaveResult(double writtenBytes, byte[] payload)
    {
        var reader = new HostPayloadReader(payload);
        var mode = (FileSaveMode)reader.ReadUInt32();
        return new FileSaveResult(reader.ReadText(), mode, (long)writtenBytes);
    }

    /// <summary>A created writer: its save mode, its id, then the file's name.</summary>
    private static BrowserFileWriter ReadWriter(byte[] payload)
    {
        var reader = new HostPayloadReader(payload);
        var mode = (FileSaveMode)reader.ReadUInt32();
        var writerId = reader.ReadText();
        return new BrowserFileWriter(writerId, reader.ReadText(), mode);
    }

    private abstract class PendingRequest
    {
        public CancellationTokenRegistration Cancellation { get; set; }

        public abstract void Complete(uint status, double first, double second, byte[] payload);

        public abstract void Abandon(CancellationToken cancellationToken);
    }

    private sealed class Pending<T>(Func<double, double, byte[], T> decode) : PendingRequest
    {
        private readonly TaskCompletionSource<T> completion = new();

        public Task<T> Task => completion.Task;

        public override void Complete(uint status, double first, double second, byte[] payload)
        {
            Cancellation.Dispose();
            switch (status)
            {
                case StatusSuccess:
                    T result;
                    try
                    {
                        result = decode(first, second, payload);
                    }
                    catch (FormatException exception)
                    {
                        completion.TrySetException(exception);
                        break;
                    }
                    completion.TrySetResult(result);
                    break;
                case StatusCancelled:
                    completion.TrySetException(new OperationCanceledException(Encoding.UTF8.GetString(payload)));
                    break;
                default:
                    completion.TrySetException(new IOException(Encoding.UTF8.GetString(payload)));
                    break;
            }
        }

        public override void Abandon(CancellationToken cancellationToken) => completion.TrySetCanceled(cancellationToken);
    }
}

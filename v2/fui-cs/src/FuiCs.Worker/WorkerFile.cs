using System.Globalization;

using NetWasm.Browser;

namespace FuiCs.Workers;

/// <summary>
/// The file a page's <c>FileWorkerProcessRequest</c> hands its worker job, and the way back for the job's output: the
/// page raises its <c>Chunk</c> event for each chunk and writes the output to the file the user picked. A job receives
/// it from its input, reads <see cref="File"/> (a stream, <see cref="ChunkBytes"/> at a time), writes its output with
/// <see cref="WriteChunk"/>, and reports the bytes processed as the first word of its progress.
/// </summary>
public sealed class WorkerFile : IDisposable
{
    // Receiving takes one message round trip; a page that stopped sharing the file never answers.
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(30);

    private readonly IWorkerHost host;

    private WorkerFile(IWorkerHost host, BrowserFile file, int chunkBytes)
    {
        this.host = host;
        File = file;
        ChunkBytes = chunkBytes;
    }

    /// <summary>The file to process; dispose the <see cref="WorkerFile"/> when done.</summary>
    public BrowserFile File { get; }

    /// <summary>The chunk size the page asked the job to read, in bytes.</summary>
    public int ChunkBytes { get; }

    /// <summary>Receives the file the running job's <paramref name="input"/> names.</summary>
    /// <exception cref="InvalidOperationException">No worker job is running.</exception>
    /// <exception cref="FormatException"><paramref name="input"/> is not a file request's input.</exception>
    /// <exception cref="OperationCanceledException">The page did not hand the file over within 30 seconds, or the token was cancelled.</exception>
    public static async Task<WorkerFile> ReceiveAsync(string input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var host = WorkerRuntime.Host ?? throw new InvalidOperationException("WorkerFile.ReceiveAsync runs inside a worker job.");
        // FileWorkerProcessRequest.Start writes the input: a marker line, the chunk size, then the share token.
        var lines = input.Split('\n');
        if (lines.Length != 3 || lines[0] != "fui-file"
            || !int.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out var chunkBytes) || chunkBytes <= 0)
        {
            throw new FormatException("The worker job's input is not from a FileWorkerProcessRequest.");
        }
        using var receive = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        receive.CancelAfter(ReceiveTimeout);
        var file = await host.ReceiveFileAsync(lines[2], receive.Token);
        return new WorkerFile(host, file, chunkBytes);
    }

    /// <summary>Sends a chunk of output to the page; chunks arrive in the order they are written.</summary>
    public void WriteChunk(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.IsEmpty)
        {
            host.WriteChunk(bytes.ToArray());
        }
    }

    /// <summary>Releases the file.</summary>
    public void Dispose() => File.Dispose();
}

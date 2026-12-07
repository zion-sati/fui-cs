using System.Globalization;

using NetWasm.Browser;

namespace FuiCs;

/// <summary>A chunk of a worker's output: where it starts in the output, the processed file's size, and its bytes.</summary>
public sealed class FileReadChunk(long offsetBytes, long fileSizeBytes, byte[] bytes)
{
    /// <summary>Where the chunk starts.</summary>
    public long OffsetBytes { get; } = offsetBytes;

    /// <summary>The size of the file being processed.</summary>
    public long FileSizeBytes { get; } = fileSizeBytes;

    /// <summary>The chunk's bytes.</summary>
    public byte[] Bytes { get; } = bytes ?? throw new ArgumentNullException(nameof(bytes));

    /// <summary>Where the next chunk starts.</summary>
    public long NextOffsetBytes => OffsetBytes + Bytes.Length;

    /// <summary>Whether the chunk reaches the end of the file's size.</summary>
    public bool ReachedEof => NextOffsetBytes >= FileSizeBytes;
}

/// <summary>A worker's progress through a file: the bytes it reports processed, the file's size, and the output file.</summary>
public sealed record FileWorkerProcessProgress(long ProcessedBytes, long TotalBytes, string? OutputFileName);

/// <summary>A worker finished a file: the bytes it last reported processed, the output file, and the job's result.</summary>
public sealed record FileWorkerProcessResult(long ProcessedBytes, string? OutputFileName, string? WorkerResult);

/// <summary>A file request failing.</summary>
public sealed class FileErrorEventArgs(string message) : EventArgs
{
    /// <summary>The error.</summary>
    public string Message { get; } = message;
}

/// <summary>
/// Processes a browser file in a worker. The page shares the file with a fui-cs worker job (the entry
/// <see cref="WorkerEntryName"/> of the worker project at <see cref="WorkerPath"/>), which receives it with
/// <c>WorkerFile.ReceiveAsync(input)</c>, reads it, writes its output with <c>WorkerFile.WriteChunk</c> and reports the
/// bytes processed as the first word of its progress. The page raises <see cref="Chunk"/> for each output chunk and,
/// with <see cref="SaveToPickedFile"/>, writes the output to a file the user picks when <see cref="Start"/> runs: call it
/// from a user gesture, such as a click handler.
/// </summary>
public sealed class FileWorkerProcessRequest : IDisposable
{
    /// <summary>The chunk size a worker is asked to read when <see cref="ChunkBytes"/> is not set: 64 KiB.</summary>
    public const int DefaultChunkBytes = 64 * 1024;

    private static readonly HashSet<FileWorkerProcessRequest> Active = [];
    private static bool installed;

    private Worker? worker;
    private IDisposable? share;
    private BrowserFileWriter? writer;
    private CancellationTokenSource? writerCreation;
    private Task pendingWrites = Task.CompletedTask;
    private long outputOffset;
    private long processedBytes;
    private bool started;
    private bool finished;

    internal FileWorkerProcessRequest(BrowserFile file)
    {
        File = file;
        SuggestedName = file.Name;
    }

    /// <summary>The file to process.</summary>
    public BrowserFile File { get; }

    /// <summary>The name the save picker suggests for the output; the file's name until set.</summary>
    public string SuggestedName
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The worker's published folder relative to the page, or its client module, as for <see cref="FuiCs.Worker"/>.</summary>
    public string WorkerPath
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>The worker entry that processes the file.</summary>
    public string WorkerEntryName
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = "";

    /// <summary>Whether the output is written to a file the user picks in the save picker.</summary>
    public bool SaveToPickedFile { get; set; }

    /// <summary>The chunk size the worker is asked to read, in bytes; <see cref="DefaultChunkBytes"/> until set.</summary>
    public int ChunkBytes { get; set; } = DefaultChunkBytes;

    /// <summary>Raised for each chunk of the worker's output, in order.</summary>
    public event Action<FileReadChunk>? Chunk;

    /// <summary>Raised for each progress report from the worker.</summary>
    public event Action<FileWorkerProcessProgress>? Progress;

    /// <summary>Raised when the worker has finished and its output is written.</summary>
    public event Action<FileWorkerProcessResult>? Completed;

    /// <summary>Raised when the save picker is closed or fails, or the worker or a write fails.</summary>
    public event Action<FileErrorEventArgs>? Error;

    /// <summary>
    /// Shares the file, opens the save picker if <see cref="SaveToPickedFile"/> is set, and starts the worker once the
    /// user has picked the output file.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The request was already started; no worker is set; <see cref="ChunkBytes"/> is not positive; or the output goes
    /// nowhere (neither <see cref="SaveToPickedFile"/> nor a <see cref="Chunk"/> handler).
    /// </exception>
    /// <exception cref="ObjectDisposedException">The request was disposed.</exception>
    /// <exception cref="ArgumentException">The file is not a browser file (it was made from bytes in .NET memory).</exception>
    public FileWorkerProcessRequest Start()
    {
        if (started)
        {
            throw new InvalidOperationException("A FileWorkerProcessRequest starts once; create another to process again.");
        }
        ObjectDisposedException.ThrowIf(finished, this);
        if (WorkerPath.Length == 0 || WorkerEntryName.Length == 0)
        {
            throw new InvalidOperationException("A FileWorkerProcessRequest needs Worker(path, entryName).");
        }
        if (ChunkBytes <= 0)
        {
            throw new InvalidOperationException("FileWorkerProcessRequest.ChunkBytes must be greater than zero.");
        }
        if (!SaveToPickedFile && Chunk is null)
        {
            throw new InvalidOperationException("A FileWorkerProcessRequest needs SaveToPickedFile or a Chunk handler.");
        }
        started = true;
        Install();
        Active.Add(this);
        share = Runtime.Abi.HostShareFile(File, out var token);
        var input = string.Create(CultureInfo.InvariantCulture, $"fui-file\n{ChunkBytes}\n{token}");
        if (!SaveToPickedFile)
        {
            StartWorker(input);
        }
        else if (!Files.Capabilities.CanProcessInWorkerToPickedFile)
        {
            Fail("Worker file processing requires the native save picker.");
        }
        else
        {
            // The picker opens now, inside the user's gesture; the worker starts once the user has picked the file.
            writerCreation = new CancellationTokenSource();
            _ = CreateWriterThenStartAsync(input, writerCreation.Token);
        }
        return this;
    }

    /// <summary>Stops the worker and raises no further events; the output file is left as written so far.</summary>
    public void Cancel() => Dispose();

    /// <summary>Cancels the request if it is running, and raises no further events.</summary>
    public void Dispose()
    {
        if (!finished)
        {
            Finish();
        }
    }

    private static void Install()
    {
        if (installed)
        {
            return;
        }
        installed = true;
        Application.Unmounting += DisposeAll;
    }

    private static void DisposeAll()
    {
        FileWorkerProcessRequest[] running = [.. Active];
        foreach (var request in running)
        {
            request.Dispose();
        }
    }

    private async Task CreateWriterThenStartAsync(string input, CancellationToken cancellationToken)
    {
        try
        {
            writer = await new FileSaveRequest { SuggestedName = SuggestedName }.CreateWriterAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (finished)
        {
            return;
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            Fail(exception.Message);
            return;
        }
        if (!finished)
        {
            StartWorker(input);
        }
    }

    private void StartWorker(string input)
    {
        var job = new Worker(WorkerPath, WorkerEntryName);
        worker = job;
        job.Progress += OnWorkerProgress;
        job.ChunkReceived += OnWorkerChunk;
        job.Completed += e => _ = CompleteAsync(e.Result);
        job.Error += e => Fail(e.Message);
        job.Start(input);
    }

    private void OnWorkerProgress(WorkerProgressEventArgs e)
    {
        var text = e.Message;
        var end = text.IndexOf(' ', StringComparison.Ordinal);
        processedBytes = long.TryParse(end < 0 ? text : text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
        Progress?.Invoke(new FileWorkerProcessProgress(processedBytes, File.Size, writer?.FileName));
    }

    private void OnWorkerChunk(byte[] bytes)
    {
        var chunk = new FileReadChunk(outputOffset, File.Size, bytes);
        outputOffset += bytes.Length;
        if (writer is { } target)
        {
            pendingWrites = WriteAfterAsync(pendingWrites, target, bytes);
        }
        Chunk?.Invoke(chunk);
    }

    // Writes go to the file in order, each after the one before it has completed.
    private async Task WriteAfterAsync(Task previous, BrowserFileWriter target, byte[] bytes)
    {
        await previous;
        if (finished)
        {
            return;
        }
        try
        {
            await target.WriteBytesChunkAsync(bytes);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            Fail(exception.Message);
        }
    }

    private async Task CompleteAsync(string workerResult)
    {
        await pendingWrites;
        if (finished)
        {
            return;
        }
        if (writer is { } target)
        {
            try
            {
                await target.FinishAsync();
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException)
            {
                Fail(exception.Message);
                return;
            }
            if (finished)
            {
                return;
            }
        }
        var handler = Completed;
        Finish();
        handler?.Invoke(new FileWorkerProcessResult(processedBytes, writer?.FileName, workerResult));
    }

    private void Fail(string message)
    {
        if (finished)
        {
            return;
        }
        var handler = Error;
        Finish();
        handler?.Invoke(new FileErrorEventArgs(message));
    }

    private void Finish()
    {
        finished = true;
        Chunk = null;
        Progress = null;
        Completed = null;
        Error = null;
        Active.Remove(this);
        worker?.Dispose();
        worker = null;
        share?.Dispose();
        share = null;
        if (writerCreation is { } creation)
        {
            writerCreation = null;
            creation.Cancel();
            creation.Dispose();
        }
    }
}

/// <summary>Fluent configuration for <see cref="FileWorkerProcessRequest"/>.</summary>
public static class FileWorkerProcessRequestExtensions
{
    extension(FileWorkerProcessRequest request)
    {
        /// <summary>Sets <see cref="FileWorkerProcessRequest.SuggestedName"/>.</summary>
        public FileWorkerProcessRequest SuggestedName(string name)
        {
            request.SuggestedName = name;
            return request;
        }

        /// <summary>Sets the worker: <paramref name="entryName"/> of the worker project at <paramref name="path"/>.</summary>
        public FileWorkerProcessRequest Worker(string path, string entryName)
        {
            request.WorkerPath = path;
            request.WorkerEntryName = entryName;
            return request;
        }

        /// <summary>Writes the output to a file the user picks, suggesting <paramref name="suggestedName"/>.</summary>
        public FileWorkerProcessRequest SaveToPickedFile(string suggestedName)
        {
            request.SuggestedName = suggestedName;
            request.SaveToPickedFile = true;
            return request;
        }

        /// <summary>Sets <see cref="FileWorkerProcessRequest.ChunkBytes"/>.</summary>
        public FileWorkerProcessRequest ChunkBytes(int bytes)
        {
            request.ChunkBytes = bytes;
            return request;
        }

        /// <summary>Adds a handler for output chunks.</summary>
        public FileWorkerProcessRequest OnChunk(Action<FileReadChunk> handler)
        {
            request.Chunk += handler;
            return request;
        }

        /// <summary>Adds a handler for progress.</summary>
        public FileWorkerProcessRequest OnProgress(Action<FileWorkerProcessProgress> handler)
        {
            request.Progress += handler;
            return request;
        }

        /// <summary>Adds a handler for completion.</summary>
        public FileWorkerProcessRequest OnCompleted(Action<FileWorkerProcessResult> handler)
        {
            request.Completed += handler;
            return request;
        }

        /// <summary>Adds a handler for errors.</summary>
        public FileWorkerProcessRequest OnError(Action<FileErrorEventArgs> handler)
        {
            request.Error += handler;
            return request;
        }
    }
}

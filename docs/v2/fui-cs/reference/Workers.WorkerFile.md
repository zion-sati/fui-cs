# WorkerFile

class in `FuiCs.Workers`: `IDisposable`

The file a page's `FileWorkerProcessRequest` hands its worker job, and the way back for the job's output: the page raises its `Chunk` event for each chunk and writes the output to the file the user picked. A job receives it from its input, reads [`WorkerFile.File`](Workers.WorkerFile.md) (a stream, [`WorkerFile.ChunkBytes`](Workers.WorkerFile.md) at a time), writes its output with [`WorkerFile.WriteChunk`](Workers.WorkerFile.md), and reports the bytes processed as the first word of its progress.

## Properties

- `ChunkBytes`: The chunk size the page asked the job to read, in bytes.
- `File`: The file to process; dispose the [`WorkerFile`](Workers.WorkerFile.md) when done.

## Methods

- `Dispose()`: Releases the file.
- `ReceiveAsync(string, CancellationToken)`: Receives the file the running job's `input` names.
- `WriteChunk(ReadOnlySpan<byte>)`: Sends a chunk of output to the page; chunks arrive in the order they are written.

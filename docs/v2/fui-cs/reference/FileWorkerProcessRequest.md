# FileWorkerProcessRequest

class in `FuiCs`: `IDisposable`

Processes a browser file in a worker. The page shares the file with a fui-cs worker job (the entry [`FileWorkerProcessRequest.WorkerEntryName`](FileWorkerProcessRequest.md) of the worker project at [`FileWorkerProcessRequest.WorkerPath`](FileWorkerProcessRequest.md)), which receives it with `WorkerFile.ReceiveAsync(input)`, reads it, writes its output with `WorkerFile.WriteChunk` and reports the bytes processed as the first word of its progress. The page raises [`FileWorkerProcessRequest.Chunk`](FileWorkerProcessRequest.md) for each output chunk and, with [`FileWorkerProcessRequest.SaveToPickedFile`](FileWorkerProcessRequest.md), writes the output to a file the user picks when [`FileWorkerProcessRequest.Start`](FileWorkerProcessRequest.md) runs: call it from a user gesture, such as a click handler.

Fluent members: [`FileWorkerProcessRequestExtensions`](FileWorkerProcessRequestExtensions.md).

## Properties

- `ChunkBytes`: The chunk size the worker is asked to read, in bytes; [`FileWorkerProcessRequest.DefaultChunkBytes`](FileWorkerProcessRequest.md) until set.
- `File`: The file to process.
- `SaveToPickedFile`: Whether the output is written to a file the user picks in the save picker.
- `SuggestedName`: The name the save picker suggests for the output; the file's name until set.
- `WorkerEntryName`: The worker entry that processes the file.
- `WorkerPath`: The worker's published folder relative to the page, or its client module, as for [`Worker`](Worker.md).

## Methods

- `Cancel()`: Stops the worker and raises no further events; the output file is left as written so far.
- `Dispose()`: Cancels the request if it is running, and raises no further events.
- `Start()`: Shares the file, opens the save picker if [`FileWorkerProcessRequest.SaveToPickedFile`](FileWorkerProcessRequest.md) is set, and starts the worker once the user has picked the output file.

## Events

- `Chunk`: Raised for each chunk of the worker's output, in order.
- `Completed`: Raised when the worker has finished and its output is written.
- `Error`: Raised when the save picker is closed or fails, or the worker or a write fails.
- `Progress`: Raised for each progress report from the worker.

## Fields

- `DefaultChunkBytes`: The chunk size a worker is asked to read when [`FileWorkerProcessRequest.ChunkBytes`](FileWorkerProcessRequest.md) is not set: 64 KiB.

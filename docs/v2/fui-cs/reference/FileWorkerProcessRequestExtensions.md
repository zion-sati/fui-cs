# FileWorkerProcessRequestExtensions

class in `FuiCs`

Fluent configuration for [`FileWorkerProcessRequest`](FileWorkerProcessRequest.md).

## Methods

- `ChunkBytes(int)`: Sets [`FileWorkerProcessRequest.ChunkBytes`](FileWorkerProcessRequest.md).
- `OnChunk(Action<FileReadChunk>)`: Adds a handler for output chunks.
- `OnCompleted(Action<FileWorkerProcessResult>)`: Adds a handler for completion.
- `OnError(Action<FileErrorEventArgs>)`: Adds a handler for errors.
- `OnProgress(Action<FileWorkerProcessProgress>)`: Adds a handler for progress.
- `SaveToPickedFile(string)`: Writes the output to a file the user picks, suggesting `suggestedName`.
- `SuggestedName(string)`: Sets [`FileWorkerProcessRequest.SuggestedName`](FileWorkerProcessRequest.md).
- `Worker(string, string)`: Sets the worker: `entryName` of the worker project at `path`.

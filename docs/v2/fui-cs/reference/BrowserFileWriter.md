# BrowserFileWriter

class in `FuiCs`

Writes a file the user chose in the save picker a chunk at a time; [`BrowserFileWriter.FinishAsync`](BrowserFileWriter.md) commits it.

## Properties

- `FileName`: The name of the file being written.
- `Mode`: How the file is saved.

## Methods

- `FinishAsync(CancellationToken)`: Commits the file once the writes before it have completed; the writer cannot write afterwards.
- `WriteBytesChunkAsync(byte[], CancellationToken)`: Appends `bytes`.
- `WriteTextChunkAsync(string, CancellationToken)`: Appends `text` as UTF-8.

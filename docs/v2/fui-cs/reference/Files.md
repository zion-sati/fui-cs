# Files

class in `FuiCs`

The browser's files: the file picker, saving, chunked writers, and processing a file in a worker. Picked and dropped files are NetWasm.Browser's `BrowserFile`, which reads as a seekable stream; dispose each when done. Pickers need a user gesture: call them from a click handler.

## Properties

- `Capabilities`: What the browser's file support offers.

## Methods

- `Open()`: A request to pick files to open.
- `ProcessFileInWorker(NetWasm.Browser.BrowserFile)`: A request to process `file` in a worker, writing the worker's output to a picked file.
- `Save()`: A request to save a file.
- `TryGetFile(string)`: The picked or dropped file with the host's id `id` (an [`ExternalDropItemInfo.Id`](ExternalDropItemInfo.md)), or null when no file has that id. Each call returns a new `BrowserFile`; dispose it when done.

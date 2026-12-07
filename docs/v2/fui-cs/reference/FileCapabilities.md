# FileCapabilities

class in `FuiCs`

What the browser's file support offers.

## Properties

- `CanPickOpen`: Whether [`FileOpenRequest.PickAsync`](FileOpenRequest.md) can open the file picker.
- `CanProcessInWorkerToPickedFile`: Whether [`FileWorkerProcessRequest.SaveToPickedFile`](FileWorkerProcessRequest.md) can write a worker's output to a file the user picks.
- `CanRead`: Whether picked and dropped files can be read.
- `CanReadChunks`: Whether a file can be read a chunk at a time, through `BrowserFile.OpenReadStream`.
- `CanSave`: Whether [`FileSaveRequest`](FileSaveRequest.md) can save a file, by the save picker or as a download.
- `CanUseNativeSavePicker`: Whether the browser has a save picker (otherwise a save downloads the file).
- `CanWriteChunks`: Whether [`FileSaveRequest.CreateWriterAsync`](FileSaveRequest.md) can write a file a chunk at a time.

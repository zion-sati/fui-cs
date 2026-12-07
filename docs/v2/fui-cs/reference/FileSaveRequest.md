# FileSaveRequest

class in `FuiCs`

Saves a file: through the browser's save picker where there is one, otherwise as a download. A chunked writer needs the save picker ([`FileCapabilities.CanWriteChunks`](FileCapabilities.md)).

## Properties

- `FileExtension`: An extension added to [`FileSaveRequest.SuggestedName`](FileSaveRequest.md) when it does not end with it (`.txt`).
- `MimeType`: The file's media type (`text/plain`); empty leaves it to the browser.
- `SuggestedName`: The name the picker or download suggests; "export" with the extension, or "export.bin", when empty.

## Methods

- `CreateWriterAsync(CancellationToken)`: Opens the save picker and returns a writer for the file the user chose.
- `SaveBytesAsync(byte[], CancellationToken)`: Saves `bytes`.
- `SaveTextAsync(string, CancellationToken)`: Saves `text` as UTF-8.

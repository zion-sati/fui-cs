# FUI-CS Browser Files and External Drops

`Files` opens, saves and writes files through the browser, and nodes accept
files dragged in from outside the page. A file is NetWasm.Browser's
`BrowserFile`: read it as a stream with `OpenReadStream()`, and dispose it when
done. A worker can process a large file a chunk at a time and write the result
to a file the user picks.

## Capabilities

Browsers differ in what they allow. `Files.Capabilities` reports what this one
offers:

| Member | Meaning |
|---|---|
| `CanPickOpen` | An open picker |
| `CanRead`, `CanReadChunks` | Reading a picked or dropped file |
| `CanSave` | Saving, through the save picker or a download |
| `CanUseNativeSavePicker` | The save picker (`showSaveFilePicker`); without it, saves download |
| `CanWriteChunks` | Writers, which need the save picker |
| `CanProcessInWorkerToPickedFile` | `ProcessFileInWorker` with `SaveToPickedFile` |

## Opening files

<!-- example: Text status -->
```csharp
var files = await Files.Open().Accept(".txt,text/plain").Multiple().PickAsync();
foreach (var file in files)
{
    using (file)
    {
        await using var stream = file.OpenReadStream();
        using var reader = new System.IO.StreamReader(stream);
        status.Text = file.Name + ": " + (await reader.ReadToEndAsync()).Length + " characters";
    }
}
```

`Accept` takes the browser's `accept` list. Closing the picker throws
`OperationCanceledException`; a failure throws `IOException`.

## Saving

<!-- example: Text status, string text -->
```csharp
var saved = await Files.Save()
    .SuggestedName("notes")
    .MimeType("text/plain")
    .FileExtension(".txt")
    .SaveTextAsync(text);
status.Text = saved.FileName + " (" + saved.Mode + ", " + saved.WrittenBytes + " bytes)";
```

`SaveBytesAsync` saves bytes. `Mode` is `NativePicker` when the user chose the
file, or `Download` when the browser has no save picker and the file
downloads instead.

## Writing in chunks

A writer writes a file a piece at a time, so a large export never has to be
held in memory whole:

<!-- example: Text status, IReadOnlyList<string> rows -->
```csharp
var writer = await Files.Save().SuggestedName("export.csv").CreateWriterAsync();
await writer.WriteTextChunkAsync("name,value\n");
foreach (var row in rows)
{
    await writer.WriteTextChunkAsync(row + "\n");
}
var result = await writer.FinishAsync();
status.Text = "wrote " + result.WrittenBytes + " bytes to " + writer.FileName;
```

Writers need the save picker (`CanWriteChunks`); without it,
`CreateWriterAsync` throws `IOException`.

Each request takes a `CancellationToken`. Cancelling stops waiting and throws
`OperationCanceledException`; a browser dialog already open stays open, and
its result is ignored. Mounting a new root cancels the requests in flight.

## External drops

A node accepts files dragged in from outside the page once it subscribes to an
external drag event, or sets `AllowExternalDrop`. The drag goes to the nearest
node, from the one under the pointer up, that allows external drops:

<!-- example: Text status -->
```csharp
var target = new FlexBox()
    .FillWidth()
    .Height(156.0f)
    .OnExternalDragOver(e => e.Proposal = new DropProposal(DragDropEffects.Copy))
    .OnExternalDrop(e =>
    {
        foreach (var item in e.Items)
        {
            using var file = item.OpenFile();
            if (file is not null)
            {
                status.Text = "dropped " + file.Name + ", " + file.Size + " bytes";
            }
        }
    });
```

- `ExternalDragEnter` and `ExternalDragOver` each start with
  `DropProposal.None`; set `Proposal` to accept. Move is preferred, then Copy,
  then Link.
- `ExternalDrop` runs only when the drop was accepted, then
  `ExternalDragLeave` ends the drag, as it does when the drag leaves the node.
- While a drag is over the page, browsers hide its files: an item has a
  placeholder name and size 0, and `OpenFile()` returns null until the drop.
  Text and links never have a file.
- These events are separate from the in-app drag and drop of
  [Events and callbacks](./EVENTS_AND_CALLBACKS.md#drag-and-drop).

## Processing a file in a worker

`Files.ProcessFileInWorker(file)` hands a file to a worker job, which reads it
a chunk at a time off the page's thread. With `SaveToPickedFile`, the page
opens the save picker at once and writes each chunk the job sends back to the
picked file; without it, the page raises `Chunk` for each one, for uploads,
indexing or search:

<!-- example: Text status -->
```csharp
FileWorkerProcessRequest Copy(NetWasm.Browser.BrowserFile file) => Files.ProcessFileInWorker(file)
    .Worker("workers/Files", "copy")
    .SaveToPickedFile("copy of " + file.Name)
    .OnProgress(p => status.Text = p.ProcessedBytes + " / " + p.TotalBytes + " bytes")
    .OnCompleted(r => status.Text = "copied to " + r.OutputFileName)
    .OnError(e => status.Text = "failed: " + e.Message)
    .Start();
```

- `Start()` throws `InvalidOperationException` without a worker, without
  `SaveToPickedFile` or a `Chunk` handler, or when started twice.
  `SaveToPickedFile` needs `CanProcessInWorkerToPickedFile`, or the request
  fails with an error.
- `ChunkBytes` sets the read size (64 KiB by default). A chunk
  (`FileReadChunk`) carries its offset, the file's size and whether it is the
  last.
- `Progress` reports the bytes processed, then exactly one of `Completed` or
  `Error`. `Cancel()` stops the job; `Dispose()` and mounting a new root stop
  it and silence it.

The worker job receives the file from its input with `WorkerFile`, and sends
its output back with `WriteChunk`. The first word of its progress is the
number of bytes processed:

<!-- example: worker -->
```csharp
public static class FileJobs
{
    public static async Task CopyAsync(string input)
    {
        using var file = await WorkerFile.ReceiveAsync(input);
        await using var stream = file.File.OpenReadStream();
        var buffer = new byte[file.ChunkBytes];
        var processed = 0L;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            file.WriteChunk(buffer.AsSpan(0, read));
            processed += read;
            WorkerRuntime.ReportProgress(processed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        WorkerRuntime.Complete(processed + " bytes");
    }
}
```

Register it as any other entry (`entries.Add("copy", FileJobs.CopyAsync)`);
see [Workers](./HOST_SERVICES_AND_WORKERS.md#workers). The page shares the file
with the worker through NetWasm.Browser (`BrowserFiles.Share`), so the job
reads it from the browser directly, without a copy through the page.
`ReceiveAsync` throws `FormatException` for an input that did not come from a
`FileWorkerProcessRequest`.

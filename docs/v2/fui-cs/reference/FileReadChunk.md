# FileReadChunk

class in `FuiCs`

A chunk of a worker's output: where it starts in the output, the processed file's size, and its bytes.

## Properties

- `Bytes`: The chunk's bytes.
- `FileSizeBytes`: The size of the file being processed.
- `NextOffsetBytes`: Where the next chunk starts.
- `OffsetBytes`: Where the chunk starts.
- `ReachedEof`: Whether the chunk reaches the end of the file's size.

# ExternalDropItemInfo

class in `FuiCs`

An item of a drag from outside the page. While the drag is over the page, browsers name the files but hide them, so a file item's size is 0 and it has no file until the drop.

## Properties

- `Id`: The host's id for the item; a dropped file's id is the one [`Files.TryGetFile`](Files.md) takes.
- `Kind`: What the item is.
- `MimeType`: The item's media type, when the browser gives one.
- `Name`: The item's name: a dropped file's name, or a placeholder while the files are hidden.
- `SizeBytes`: The item's size in bytes; 0 while the files are hidden.

## Methods

- `OpenFile()`: The dropped file, or null: during the drag (browsers hide the files until the drop), and for text and links. Each call returns a new `BrowserFile`; dispose it when done.

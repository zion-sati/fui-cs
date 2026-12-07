# FileOpenRequest

class in `FuiCs`

Picks files to open with the browser's file picker.

## Properties

- `Accept`: The file types the picker offers, as an input's `accept` attribute (`.txt,image/*`); empty offers every file.
- `Multiple`: Whether the user can pick more than one file.

## Methods

- `PickAsync(CancellationToken)`: Opens the picker and returns the files the user picked; dispose each when done.

# ExternalDropEventArgs

class in `FuiCs`: `EventArgs`

A drag from outside the page entering, moving over, leaving or dropping on a node.

## Properties

- `Items`: The dragged items.
- `Modifiers`: The modifier keys held.
- `Proposal`: Set by external drag-enter and drag-over handlers to accept the drop. Starts as [`DropProposal.None`](DropProposal.md) for each.
- `X`: The pointer's position on the canvas.
- `Y`: The pointer's position on the canvas.

namespace FuiCs;

public abstract partial class Node
{
    private bool allowExternalDrop;
    private Action<ExternalDropEventArgs>? externalDragEnter;
    private Action<ExternalDropEventArgs>? externalDragOver;
    private Action<ExternalDropEventArgs>? externalDragLeave;
    private Action<ExternalDropEventArgs>? externalDrop;

    /// <summary>
    /// Whether files, text and links dragged in from outside the page can drop on this node or its descendants.
    /// Subscribing to an external drop event turns it on.
    /// </summary>
    public bool AllowExternalDrop
    {
        get => allowExternalDrop;
        set
        {
            allowExternalDrop = value;
            if (value)
            {
                RequireInteractive();
                ExternalDropManager.Install();
            }
        }
    }

    /// <summary>An external drag entered this drop target; handlers set <see cref="ExternalDropEventArgs.Proposal"/> to accept it.</summary>
    public event Action<ExternalDropEventArgs>? ExternalDragEnter
    {
        add => AddExternalDropHandler(ref externalDragEnter, value);
        remove => externalDragEnter -= value;
    }

    /// <summary>An external drag moved over this drop target; handlers set <see cref="ExternalDropEventArgs.Proposal"/> to accept it.</summary>
    public event Action<ExternalDropEventArgs>? ExternalDragOver
    {
        add => AddExternalDropHandler(ref externalDragOver, value);
        remove => externalDragOver -= value;
    }

    /// <summary>Raised when an external drag leaves the node, and after a drop on it.</summary>
    public event Action<ExternalDropEventArgs>? ExternalDragLeave
    {
        add => AddExternalDropHandler(ref externalDragLeave, value);
        remove => externalDragLeave -= value;
    }

    /// <summary>Raised when an external drag the node accepted drops on it; each file item's <see cref="ExternalDropItemInfo.OpenFile"/> gives its file.</summary>
    public event Action<ExternalDropEventArgs>? ExternalDrop
    {
        add => AddExternalDropHandler(ref externalDrop, value);
        remove => externalDrop -= value;
    }

    internal bool HasExternalDragEnterHandler => externalDragEnter is not null;

    internal bool HasExternalDragOverHandler => externalDragOver is not null;

    internal DropProposal RaiseExternalDragEnter(ExternalDropEventArgs e) => RaiseForProposal(externalDragEnter, e);

    internal DropProposal RaiseExternalDragOver(ExternalDropEventArgs e) => RaiseForProposal(externalDragOver, e);

    internal void RaiseExternalDragLeave(ExternalDropEventArgs e) => externalDragLeave?.Invoke(e);

    internal void RaiseExternalDrop(ExternalDropEventArgs e) => externalDrop?.Invoke(e);

    private static DropProposal RaiseForProposal(Action<ExternalDropEventArgs>? handlers, ExternalDropEventArgs e)
    {
        e.Proposal = DropProposal.None;
        handlers?.Invoke(e);
        return e.Proposal;
    }

    private void AddExternalDropHandler(ref Action<ExternalDropEventArgs>? handlers, Action<ExternalDropEventArgs>? handler)
    {
        if (handler is null)
        {
            return;
        }
        handlers += handler;
        AllowExternalDrop = true;
    }
}

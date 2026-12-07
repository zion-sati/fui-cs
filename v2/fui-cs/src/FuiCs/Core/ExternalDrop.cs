using FuiCs.Hosting;

using NetWasm.Browser;

namespace FuiCs;

/// <summary>What an item dragged in from outside the page is.</summary>
public enum ExternalDropItemKind
{
    /// <summary>A file.</summary>
    File = 1,

    /// <summary>Text.</summary>
    Text = 2,

    /// <summary>A link.</summary>
    Uri = 3,
}

/// <summary>
/// An item of a drag from outside the page. While the drag is over the page, browsers name the files but hide them,
/// so a file item's size is 0 and it has no file until the drop.
/// </summary>
public sealed class ExternalDropItemInfo(string id, ExternalDropItemKind kind, string name, string? mimeType = null, double sizeBytes = 0.0)
{
    /// <summary>The host's id for the item; a dropped file's id is the one <see cref="Files.TryGetFile"/> takes.</summary>
    public string Id { get; } = id ?? throw new ArgumentNullException(nameof(id));

    /// <summary>What the item is.</summary>
    public ExternalDropItemKind Kind { get; } = kind;

    /// <summary>The item's name: a dropped file's name, or a placeholder while the files are hidden.</summary>
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>The item's media type, when the browser gives one.</summary>
    public string? MimeType { get; } = mimeType;

    /// <summary>The item's size in bytes; 0 while the files are hidden.</summary>
    public double SizeBytes { get; } = sizeBytes;

    /// <summary>
    /// The dropped file, or null: during the drag (browsers hide the files until the drop), and for text and links.
    /// Each call returns a new <see cref="BrowserFile"/>; dispose it when done.
    /// </summary>
    public BrowserFile? OpenFile() => Kind == ExternalDropItemKind.File ? Files.TryGetFile(Id) : null;
}

/// <summary>A drag from outside the page entering, moving over, leaving or dropping on a node.</summary>
public sealed class ExternalDropEventArgs(float x, float y, KeyModifier modifiers, IReadOnlyList<ExternalDropItemInfo> items) : EventArgs
{
    /// <summary>The pointer's position on the canvas.</summary>
    public float X { get; } = x;

    /// <summary>The pointer's position on the canvas.</summary>
    public float Y { get; } = y;

    /// <summary>The modifier keys held.</summary>
    public KeyModifier Modifiers { get; } = modifiers;

    /// <summary>The dragged items.</summary>
    public IReadOnlyList<ExternalDropItemInfo> Items { get; } = items;

    /// <summary>
    /// Set by external drag-enter and drag-over handlers to accept the drop. Starts as <see cref="DropProposal.None"/>
    /// for each.
    /// </summary>
    public DropProposal Proposal { get; set; }
}

/// <summary>The host's external drag events, as <c>__fui_on_external_drag_event</c> passes them.</summary>
internal enum ExternalDragEventType : uint
{
    Enter = 1,
    Over = 2,
    Leave = 3,
    Drop = 4,
}

/// <summary>
/// Routes drags from outside the page to the nearest node, from the one under the pointer up, that allows external
/// drops: enter and leave as the target changes, over on each move, then the drop when the target accepted it.
/// </summary>
internal static class ExternalDropManager
{
    private static Node? activeTarget;
    private static DragDropEffects activeEffect;
    private static bool installed;

    /// <summary>Takes the host's external drag events, once a node first allows external drops.</summary>
    public static void Install()
    {
        if (installed)
        {
            return;
        }
        installed = true;
        HostEvents.ExternalDragEvent = HandleHostEvent;
        EventRouter.NodeDestroyed += HandleNodeDestroyed;
    }

    public static DragDropEffects HandleEvent(
        Node? pointedNode,
        ExternalDragEventType eventType,
        float x,
        float y,
        KeyModifier modifiers,
        IReadOnlyList<ExternalDropItemInfo> items)
    {
        if (eventType == ExternalDragEventType.Leave)
        {
            Finish(x, y, modifiers, items);
            return DragDropEffects.None;
        }

        var target = ResolveDropTarget(pointedNode);
        var args = new ExternalDropEventArgs(x, y, modifiers, items);
        var proposal = DropProposal.None;
        if (!ReferenceEquals(target, activeTarget))
        {
            activeTarget?.RaiseExternalDragLeave(args);
            activeTarget = target;
            activeEffect = DragDropEffects.None;
            if (target is not null && target.HasExternalDragEnterHandler)
            {
                proposal = target.RaiseExternalDragEnter(args);
            }
        }

        if (target is null)
        {
            activeEffect = DragDropEffects.None;
            return DragDropEffects.None;
        }

        if (target.HasExternalDragOverHandler)
        {
            proposal = target.RaiseExternalDragOver(args);
        }
        else if (proposal == DropProposal.None)
        {
            proposal = new DropProposal(activeEffect);
        }

        var effect = NormalizeEffect(proposal.Effect);
        activeEffect = effect;
        if (eventType == ExternalDragEventType.Drop)
        {
            if (effect != DragDropEffects.None)
            {
                target.RaiseExternalDrop(args);
            }
            Finish(x, y, modifiers, items);
        }
        return effect;
    }

    public static void Reset()
    {
        activeTarget = null;
        activeEffect = DragDropEffects.None;
    }

    /// <summary>
    /// The items: a count, then per item its kind, size (a double), id, name and media type. A truncated payload
    /// yields the items before the cut.
    /// </summary>
    internal static IReadOnlyList<ExternalDropItemInfo> ReadItems(byte[] payload)
    {
        var items = new List<ExternalDropItemInfo>();
        if (payload.Length == 0)
        {
            return items;
        }
        try
        {
            var reader = new HostPayloadReader(payload);
            var count = reader.ReadUInt32();
            for (var index = 0u; index < count; ++index)
            {
                var kind = (ExternalDropItemKind)reader.ReadUInt32();
                var sizeBytes = reader.ReadDouble();
                var id = reader.ReadText();
                var name = reader.ReadText();
                var mimeType = reader.ReadText();
                items.Add(new ExternalDropItemInfo(id, kind, name, mimeType.Length > 0 ? mimeType : null, sizeBytes));
            }
        }
        catch (FormatException)
        {
            Logger.Warn("ExternalDrop", "The host's external drop payload was truncated after " + items.Count + " items.");
        }
        return items;
    }

    private static uint HandleHostEvent(uint eventType, ulong handle, float x, float y, uint modifiers, byte[] payload) =>
        (uint)HandleEvent(EventRouter.ResolveNode(handle), (ExternalDragEventType)eventType, x, y, (KeyModifier)modifiers, ReadItems(payload));

    private static void HandleNodeDestroyed(Node node)
    {
        if (ReferenceEquals(activeTarget, node))
        {
            Reset();
        }
    }

    private static Node? ResolveDropTarget(Node? pointedNode)
    {
        for (var current = pointedNode; current is not null; current = current.Parent)
        {
            if (current.AllowExternalDrop)
            {
                return current;
            }
        }
        return null;
    }

    // Move is preferred, then Copy, then Link; anything else refuses the drop.
    private static DragDropEffects NormalizeEffect(DragDropEffects candidate) =>
        (candidate & DragDropEffects.Move) != 0 ? DragDropEffects.Move
        : (candidate & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
        : (candidate & DragDropEffects.Link) != 0 ? DragDropEffects.Link
        : DragDropEffects.None;

    private static void Finish(float x, float y, KeyModifier modifiers, IReadOnlyList<ExternalDropItemInfo> items)
    {
        var target = activeTarget;
        Reset();
        target?.RaiseExternalDragLeave(new ExternalDropEventArgs(x, y, modifiers, items));
    }
}

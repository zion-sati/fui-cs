using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

using FuiCs.Hosting;

using NetWasm.Browser;

using TUnit.Assertions;
using TUnit.Core;

namespace FuiCs.Tests;

public sealed class ExternalDropTests
{
    /// <summary>Counts a target's external drag events and keeps the first item it last saw (the reference's harness).</summary>
    private sealed class DropLog(DragDropEffects proposal)
    {
        public int Enter { get; private set; }

        public int Over { get; private set; }

        public int Leave { get; private set; }

        public int Drop { get; private set; }

        public string LastItem { get; private set; } = "";

        public void Attach(Node target, bool withOver = true)
        {
            target.ExternalDragEnter += e =>
            {
                Enter++;
                Capture(e);
                e.Proposal = new DropProposal(proposal);
            };
            if (withOver)
            {
                target.ExternalDragOver += e =>
                {
                    Over++;
                    Capture(e);
                    e.Proposal = new DropProposal(proposal);
                };
            }
            target.ExternalDragLeave += _ => Leave++;
            target.ExternalDrop += e =>
            {
                Drop++;
                Capture(e);
            };
        }

        private void Capture(ExternalDropEventArgs e) =>
            LastItem = e.Items.Count == 0 ? "" : $"{e.Items[0].Name} {e.Items[0].MimeType} {e.Items[0].SizeBytes}";
    }

    private static List<ExternalDropItemInfo> Items() => [new("external-drop-1", ExternalDropItemKind.File, "todo.txt", "text/plain", 10.0)];

    /// <summary>The managed harness's external drop payload for <paramref name="items"/>.</summary>
    private static byte[] Payload(params (ExternalDropItemKind Kind, double Size, string Id, string Name, string Mime)[] items)
    {
        var bytes = new List<byte>();
        FilePayloads.AddUInt32(bytes, (uint)items.Length);
        foreach (var item in items)
        {
            FilePayloads.AddUInt32(bytes, (uint)item.Kind);
            bytes.AddRange(System.BitConverter.GetBytes(item.Size));
            FilePayloads.AddText(bytes, item.Id);
            FilePayloads.AddText(bytes, item.Name);
            FilePayloads.AddText(bytes, item.Mime);
        }
        return [.. bytes];
    }

    [Test]
    public async Task AFileDragRoutesThroughEnterOverDropAndLeave()
    {
        TestRuntime.Start();
        var root = new TestNode();
        var target = new TestNode();
        root.AddChild(target);
        root.Build();
        var log = new DropLog(DragDropEffects.Copy);
        log.Attach(target);

        var enter = ExternalDropManager.HandleEvent(target, ExternalDragEventType.Enter, 12, 18, KeyModifier.None, Items());
        var over = ExternalDropManager.HandleEvent(target, ExternalDragEventType.Over, 14, 19, KeyModifier.None, Items());
        var drop = ExternalDropManager.HandleEvent(target, ExternalDragEventType.Drop, 16, 20, KeyModifier.None, Items());

        await Assert.That($"{enter} {over} {drop}").IsEqualTo("Copy Copy Copy");
        await Assert.That($"{log.Enter} {log.Over} {log.Leave} {log.Drop}").IsEqualTo("1 3 1 1");
        await Assert.That(log.LastItem).IsEqualTo("todo.txt text/plain 10");
    }

    [Test]
    public async Task TheNearestAllowingAncestorIsTheTargetAndItChangesWithThePointer()
    {
        TestRuntime.Start();
        var root = new TestNode();
        var targetA = new TestNode();
        var childA = new TestNode();
        var targetB = new TestNode();
        targetA.AddChild(childA);
        root.AddChild(targetA);
        root.AddChild(targetB);
        root.Build();
        var logA = new DropLog(DragDropEffects.Copy);
        logA.Attach(targetA, withOver: false);
        var logB = new DropLog(DragDropEffects.Move | DragDropEffects.Copy);
        logB.Attach(targetB);

        var effectA = ExternalDropManager.HandleEvent(childA, ExternalDragEventType.Enter, 5, 5, KeyModifier.None, Items());
        var effectB = ExternalDropManager.HandleEvent(targetB, ExternalDragEventType.Over, 22, 8, KeyModifier.None, Items());
        ExternalDropManager.HandleEvent(null, ExternalDragEventType.Leave, 40, 12, KeyModifier.None, Items());

        await Assert.That($"{effectA} {effectB}").IsEqualTo("Copy Move");
        await Assert.That($"{logA.Enter} {logA.Leave} {logB.Enter} {logB.Over} {logB.Leave}").IsEqualTo("1 1 1 1 1");
    }

    [Test]
    public async Task ARefusedDropLeavesWithoutDroppingAndAnUnwillingTreeRefuses()
    {
        TestRuntime.Start();
        var root = new TestNode();
        var target = new TestNode();
        root.AddChild(target);
        root.Build();
        var log = new DropLog(DragDropEffects.None);
        log.Attach(target);

        var drop = ExternalDropManager.HandleEvent(target, ExternalDragEventType.Drop, 1, 1, KeyModifier.None, Items());
        var outside = ExternalDropManager.HandleEvent(root, ExternalDragEventType.Over, 1, 1, KeyModifier.None, Items());

        await Assert.That($"{drop} {outside}").IsEqualTo("None None");
        await Assert.That($"{log.Enter} {log.Leave} {log.Drop}").IsEqualTo("1 1 0");
    }

    [Test]
    public async Task TheHostsEventDecodesItsItemsAndReturnsTheEffect()
    {
        TestRuntime.Start();
        var root = new TestNode();
        var target = new TestNode();
        root.AddChild(target);
        root.Build();
        var seen = new List<string>();
        target.ExternalDragOver += e =>
        {
            foreach (var item in e.Items)
            {
                seen.Add($"{item.Id} {item.Kind} {item.Name} {item.MimeType ?? "-"} {item.SizeBytes}");
            }
            e.Proposal = new DropProposal(DragDropEffects.Link);
        };

        var effect = HostEvents.OnExternalDragEvent(2, target.Handle, 3, 4, 0, Payload(
            (ExternalDropItemKind.File, 0, "external-drop-1", "Dropped file 1", ""),
            (ExternalDropItemKind.Text, 5, "external-drop-2", "note", "text/plain")));

        await Assert.That(effect).IsEqualTo(4u);
        await Assert.That(string.Join("|", seen)).IsEqualTo("external-drop-1 File Dropped file 1 - 0|external-drop-2 Text note text/plain 5");
    }

    [Test]
    public async Task ATruncatedPayloadKeepsTheItemsBeforeTheCut()
    {
        var abi = TestRuntime.Start();
        var payload = Payload((ExternalDropItemKind.File, 3, "external-drop-1", "a.txt", "text/plain"), (ExternalDropItemKind.File, 4, "external-drop-2", "b.txt", "text/plain"));

        var items = ExternalDropManager.ReadItems(payload[..^4]);

        await Assert.That(items.Count).IsEqualTo(1);
        await Assert.That(items[0].Name).IsEqualTo("a.txt");
        await Assert.That(abi.CountOf("fui_log")).IsEqualTo(1);
    }

    [Test]
    public async Task ADroppedFileItemOpensItsFileAndOtherItemsHaveNone()
    {
        var abi = TestRuntime.Start(new FileAbi());
        abi.StoredFiles["external-drop-1"] = BrowserFile.FromBytes("todo.txt", Encoding.UTF8.GetBytes("milk"), "text/plain");
        var dropped = new ExternalDropItemInfo("external-drop-1", ExternalDropItemKind.File, "todo.txt", "text/plain", 4);
        var hidden = new ExternalDropItemInfo("external-drop-2", ExternalDropItemKind.File, "Dropped file", null, 0);
        var text = new ExternalDropItemInfo("external-drop-1", ExternalDropItemKind.Text, "todo.txt");

        await Assert.That(dropped.OpenFile()?.Size).IsEqualTo(4L);
        await Assert.That(hidden.OpenFile()).IsNull();
        await Assert.That(text.OpenFile()).IsNull();
    }

    [Test]
    public async Task ADestroyedTargetIsForgotten()
    {
        TestRuntime.Start();
        var root = new TestNode();
        var target = new TestNode();
        var other = new TestNode();
        root.AddChild(target);
        root.AddChild(other);
        root.Build();
        var log = new DropLog(DragDropEffects.Copy);
        log.Attach(target);
        var otherLog = new DropLog(DragDropEffects.Copy);
        otherLog.Attach(other);
        ExternalDropManager.HandleEvent(target, ExternalDragEventType.Enter, 1, 1, KeyModifier.None, Items());

        EventRouter.Unregister(target.Handle);
        ExternalDropManager.HandleEvent(other, ExternalDragEventType.Over, 1, 1, KeyModifier.None, Items());

        await Assert.That($"{log.Enter} {log.Leave} {otherLog.Enter}").IsEqualTo("1 0 1");
    }

    [Test]
    public async Task SubscribingTurnsExternalDropsOnAndTheFluentFormsMatch()
    {
        TestRuntime.Start();
        var log = new List<string>();
        var node = new TestNode()
            .AllowExternalDrop(false)
            .OnExternalDragEnter(_ => log.Add("enter"))
            .OnExternalDragOver(_ => log.Add("over"))
            .OnExternalDragLeave(_ => log.Add("leave"))
            .OnExternalDrop(_ => log.Add("drop"));
        var off = new TestNode().AllowExternalDrop().AllowExternalDrop(false);

        await Assert.That(node.AllowExternalDrop).IsTrue();
        await Assert.That(off.AllowExternalDrop).IsFalse();
    }
}

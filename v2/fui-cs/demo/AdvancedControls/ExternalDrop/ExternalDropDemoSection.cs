using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using FuiCs;
using FuiCs.Demo.DesignSystem;

using NetWasm.Browser;

namespace FuiCs.Demo.AdvancedControls.ExternalDrop;

/// <summary>
/// A retained target that accepts files dragged in from outside the page, and copies the dropped file into a file the
/// user picks: a worker reads it in chunks and hashes it, and the page writes each chunk to the picked file.
/// </summary>
internal sealed class ExternalDropDemoSection : IDisposable
{
    private readonly string workerPath;
    private readonly Text statusText = new DemoText("", DemoTextRecipe.StatusValue).FontSize(15.0f).NodeId("external-drop-status");
    private readonly Text itemsText = new DemoText("", DemoTextRecipe.StatusSupporting).FontSize(15.0f).MaxLines(4).NodeId("external-drop-items");
    private readonly Text capabilityText = new DemoText("", DemoTextRecipe.StatusSupporting).FontSize(14.0f).MaxLines(3).NodeId("external-drop-capabilities");
    private readonly Text dropTitleText = new DemoText("Drop files here", DemoTextRecipe.SectionTitle).FontSize(18.0f);
    private readonly Text dropBodyText = new DemoText(
            "The drop target receives a first-class BrowserFile handle, then the sample copies it through a Worker-read plus picker-write pipeline. Chunk payloads hop back with zero-copy transfer-list handoff.",
            DemoTextRecipe.Supporting)
        .FontSize(15.0f)
        .MaxLines(3);
    private readonly Button copyButton;
    private readonly FlexBox dropTarget;
    private readonly FlexBox body;
    private readonly List<ExternalDropItemInfo> lastItems = [];
    private readonly IDisposable themeSubscription;
    private Theme theme = Theme.Active.Value;
    private bool hoveringAccepted;
    private bool ignoreNextLeave;
    private BrowserFile? droppedFile;
    private FileWorkerProcessRequest? activeCopyRequest;

    /// <param name="workerPath">The route's worker, whose <c>fileProcessorWorker</c> job copies the file.</param>
    public ExternalDropDemoSection(string workerPath)
    {
        this.workerPath = workerPath;
        copyButton = new Button("Save dropped file copy")
            .NodeId("external-drop-copy")
            .FillWidth()
            .Height(48.0f)
            .Padding(14.0f)
            .CornerRadius(16.0f)
            .OnClick(_ => StartDroppedFileCopy());
        dropTarget = new FlexBox()
            .NodeId("external-drop-target")
            .FillWidth()
            .Height(156.0f)
            .Padding(18.0f)
            .CornerRadius(20.0f)
            .AllowExternalDrop()
            .OnExternalDragEnter(HandleExternalDrag)
            .OnExternalDragOver(HandleExternalDrag)
            .OnExternalDragLeave(_ => HandleExternalLeave())
            .OnExternalDrop(HandleExternalDrop)
            .SemanticRole(SemanticRole.Form)
            .SemanticLabel("External file drop target")
            .Child(FlexBox.Column(dropTitleText, Spacer(8.0f), dropBodyText).FillWidth());
        var hintText = new DemoText(
                "Drop a file here, then choose Save dropped file copy. This demo keeps the save picker on the main thread, reads the dropped file in a dedicated Worker, and transfers each ArrayBuffer chunk back with a postMessage transfer list before writing it into the picked target file.",
                DemoTextRecipe.Hint)
            .FontSize(15.0f)
            .MaxLines(6);
        body = FlexBox.Column(
                dropTarget,
                Spacer(14.0f),
                statusText,
                Spacer(6.0f),
                itemsText,
                Spacer(8.0f),
                copyButton,
                Spacer(8.0f),
                capabilityText,
                Spacer(10.0f),
                hintText)
            .FillWidth();
        SyncStatus("External drop status: idle");
        itemsText.Text = "External drop items: none";
        SyncCapabilities();
        themeSubscription = Theme.Active.Subscribe(next =>
        {
            theme = next;
            ApplyTheme();
        });
        ApplyTheme();
    }

    public RoutePageSection BuildSection() => RoutePageSection.Create(
        "External file drop",
        "Drop a browser file onto a retained target, keep the in-app DragSession model separate, and then copy the dropped BrowserFile into a picked target file with worker-side chunk reads, transfer-list handoff, and main-thread picker-owned writes.",
        body);

    public void Dispose()
    {
        themeSubscription.Dispose();
        activeCopyRequest?.Dispose();
        activeCopyRequest = null;
        droppedFile?.Dispose();
        droppedFile = null;
    }

    private static FlexBox Spacer(float height) => new FlexBox().FillWidth().Height(height);

    private static string DescribeItemCount(int count) =>
        count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " file" : " files");

    private static string DescribeItem(ExternalDropItemInfo item)
    {
        var kindLabel = item.Kind == ExternalDropItemKind.File ? "file" : "item";
        var mimeLabel = string.IsNullOrEmpty(item.MimeType) ? "unknown" : item.MimeType;
        return string.Create(CultureInfo.InvariantCulture, $"{item.Name} ({kindLabel}, {mimeLabel}, {(int)item.SizeBytes} bytes)");
    }

    private static string CopyFileName(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 ? string.Concat(name.AsSpan(0, dot), "-copy", name.AsSpan(dot)) : name + "-copy";
    }

    private void HandleExternalDrag(ExternalDropEventArgs args)
    {
        ignoreNextLeave = false;
        ReplaceItems(args.Items);
        var itemCount = args.Items.Count;
        if (itemCount == 0)
        {
            hoveringAccepted = false;
            SyncStatus("External drop status: ignoring non-file drag");
            ApplyTheme();
            return;
        }
        hoveringAccepted = true;
        SyncStatus("External drop status: hovering " + DescribeItemCount(itemCount) + " • effect Copy");
        ApplyTheme();
        args.Proposal = new DropProposal(DragDropEffects.Copy);
    }

    private void HandleExternalLeave()
    {
        if (ignoreNextLeave)
        {
            ignoreNextLeave = false;
            return;
        }
        hoveringAccepted = false;
        SyncStatus(lastItems.Count > 0 ? "External drop status: ready for another drop" : "External drop status: idle");
        ApplyTheme();
    }

    private void HandleExternalDrop(ExternalDropEventArgs args)
    {
        hoveringAccepted = false;
        ignoreNextLeave = true;
        ReplaceItems(args.Items);
        droppedFile?.Dispose();
        droppedFile = ResolveDroppedFile(args.Items);
        SyncStatus("External drop status: dropped " + DescribeItemCount(args.Items.Count) + " • effect Copy");
        ApplyTheme();
    }

    private void StartDroppedFileCopy()
    {
        var file = droppedFile;
        if (file is null)
        {
            SyncStatus("External drop status: drop a file first");
            return;
        }
        if (activeCopyRequest is not null)
        {
            SyncStatus("External drop status: worker copy already running");
            return;
        }
        if (!Files.Capabilities.CanProcessInWorkerToPickedFile)
        {
            SyncStatus("External drop status: this browser needs worker plus native save-picker support for the worker copy demo");
            return;
        }
        var suggestedName = CopyFileName(file.Name);
        activeCopyRequest = Files.ProcessFileInWorker(file)
            .Worker(workerPath, "fileProcessorWorker")
            .SaveToPickedFile(suggestedName)
            .OnProgress(HandleCopyProgress)
            .OnCompleted(HandleCopyCompleted)
            .OnError(e => HandleCopyError(e.Message))
            .Start();
        SyncStatus("External drop status: starting worker copy for " + file.Name + " with transfer-list chunk handoff to " + suggestedName);
        ApplyTheme();
    }

    private void HandleCopyProgress(FileWorkerProcessProgress progress) => SyncStatus(string.Create(
        CultureInfo.InvariantCulture,
        $"External drop status: worker copying {progress.ProcessedBytes} / {progress.TotalBytes} bytes to {progress.OutputFileName ?? "(stream)"}..."));

    private void HandleCopyCompleted(FileWorkerProcessResult result)
    {
        EndCopy();
        var hashDisplay = result.WorkerResult is null ? "" : " — hash: " + result.WorkerResult;
        SyncStatus(string.Create(
            CultureInfo.InvariantCulture,
            $"External drop status: worker copied {result.ProcessedBytes} bytes to {result.OutputFileName ?? "(stream)"}.{hashDisplay}"));
        ApplyTheme();
    }

    private void HandleCopyError(string message)
    {
        EndCopy();
        SyncStatus("External drop status: worker copy failed • " + message);
        ApplyTheme();
    }

    private void EndCopy()
    {
        activeCopyRequest?.Dispose();
        activeCopyRequest = null;
    }

    private void ReplaceItems(IReadOnlyList<ExternalDropItemInfo> items)
    {
        lastItems.Clear();
        lastItems.AddRange(items);
        itemsText.Text = "External drop items: " + DescribeItems();
    }

    private string DescribeItems()
    {
        if (lastItems.Count == 0)
        {
            return "none";
        }
        var summary = new StringBuilder();
        foreach (var item in lastItems)
        {
            if (summary.Length > 0)
            {
                summary.Append(" | ");
            }
            summary.Append(DescribeItem(item));
        }
        return summary.ToString();
    }

    private void SyncStatus(string text) => statusText.Text = text;

    private void SyncCapabilities()
    {
        var capabilities = Files.Capabilities;
        capabilityText.Text =
            "File bridge capabilities: open=" + YesNo(capabilities.CanPickOpen)
            + " • chunk-read=" + YesNo(capabilities.CanReadChunks)
            + " • save=" + YesNo(capabilities.CanSave)
            + " • native-save-picker=" + YesNo(capabilities.CanUseNativeSavePicker)
            + " • worker-process-save=" + YesNo(capabilities.CanProcessInWorkerToPickedFile);

        static string YesNo(bool value) => value ? "yes" : "no";
    }

    private static BrowserFile? ResolveDroppedFile(IReadOnlyList<ExternalDropItemInfo> items)
    {
        foreach (var item in items)
        {
            if (item.OpenFile() is { } file)
            {
                return file;
            }
        }
        return null;
    }

    private bool CanCopyDroppedFile() =>
        droppedFile is not null && activeCopyRequest is null && Files.Capabilities.CanProcessInWorkerToPickedFile;

    private void ApplyTheme()
    {
        var colors = theme.Colors;
        dropTarget
            .Background(hoveringAccepted ? colors.AccentHovered : DemoColors.CardBackgroundAlt(theme))
            .Border(1.0f, hoveringAccepted ? colors.Accent : DemoColors.DividerColor(theme));
        var canCopy = CanCopyDroppedFile();
        copyButton
            .Background(canCopy ? DemoColors.CardBackgroundAlt(theme) : DemoColors.CardBackground(theme))
            .Border(1.0f, DemoColors.DividerColor(theme))
            .TextColor(canCopy ? DemoColors.PrimaryText(theme) : DemoColors.MutedText(theme));
        dropTitleText.TextColor(hoveringAccepted ? colors.Surface : DemoColors.PrimaryText(theme));
        dropBodyText.TextColor(hoveringAccepted ? colors.Surface : DemoColors.MutedText(theme));
        statusText.TextColor(DemoColors.PrimaryText(theme));
        itemsText.TextColor(DemoColors.MutedText(theme));
        capabilityText.TextColor(DemoColors.MutedText(theme));
    }
}

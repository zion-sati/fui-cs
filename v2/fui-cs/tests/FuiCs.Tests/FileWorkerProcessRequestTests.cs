using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

using FuiCs.Hosting;

using NetWasm.Browser;

using TUnit.Assertions;
using TUnit.Core;

namespace FuiCs.Tests;

public sealed class FileWorkerProcessRequestTests
{
    private const uint Success = 1;
    private const uint Cancelled = 2;
    private const uint Failed = 3;
    private const uint AllCapabilities = 0b111_1111;

    private static BrowserFile Source() => BrowserFile.FromBytes("photo.raw", new byte[10], "application/octet-stream");

    private static uint WorkerId(FileAbi abi) => abi.LastRequestId("fui_worker_start_string");

    [Test]
    public async Task ChunksProgressAndTheResultArriveInOrderWithoutAnOutputFile()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var events = new List<string>();
        var request = Files.ProcessFileInWorker(Source())
            .Worker("workers/Files", "hash")
            .OnChunk(chunk => events.Add($"chunk {chunk.OffsetBytes}+{chunk.Bytes.Length}/{chunk.FileSizeBytes} eof={chunk.ReachedEof}"))
            .OnProgress(progress => events.Add($"progress {progress.ProcessedBytes}/{progress.TotalBytes} {progress.OutputFileName ?? "-"}"))
            .OnCompleted(result => events.Add($"completed {result.ProcessedBytes} {result.OutputFileName ?? "-"} {result.WorkerResult}"))
            .Start();

        var start = abi.Named("fui_worker_start_string")[0].Arguments;
        HostEvents.OnWorkerChunk(WorkerId(abi), [1, 2, 3, 4, 5, 6]);
        HostEvents.OnWorkerMessage(WorkerId(abi), 0, "6 of 10");
        HostEvents.OnWorkerChunk(WorkerId(abi), [7, 8, 9, 10]);
        HostEvents.OnWorkerMessage(WorkerId(abi), 0, "10");
        HostEvents.OnWorkerMessage(WorkerId(abi), 1, "{\"hash\":1}");
        await Task.Yield();

        await Assert.That(string.Join("|", start[1], start[2], start[3])).IsEqualTo("workers/Files|hash|fui-file\n65536\nfile-share-1");
        await Assert.That(string.Join("|", events)).IsEqualTo(
            "chunk 0+6/10 eof=False|progress 6/10 -|chunk 6+4/10 eof=True|progress 10/10 -|completed 10 - {\"hash\":1}");
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
        await Assert.That(abi.CountOf("fui_file_create_writer")).IsEqualTo(0);
        request.Dispose();
    }

    [Test]
    public async Task SavingToAPickedFileOpensThePickerAtOnceAndStartsTheWorkerOnceItIsPicked()
    {
        var abi = TestRuntime.Start(new FileAbi { CapabilityBits = AllCapabilities });
        var events = new List<string>();
        Files.ProcessFileInWorker(Source())
            .Worker("workers/Files", "copy")
            .SaveToPickedFile("photo-copy.raw")
            .OnProgress(progress => events.Add($"progress {progress.ProcessedBytes} {progress.OutputFileName}"))
            .OnCompleted(result => events.Add($"completed {result.ProcessedBytes} {result.OutputFileName} {result.WorkerResult}"))
            .Start();

        await Assert.That(abi.Named("fui_file_create_writer")[0].Arguments[1]).IsEqualTo((object)"photo-copy.raw");
        await Assert.That(abi.CountOf("fui_worker_start_string")).IsEqualTo(0);
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_create_writer"), Success, 0, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "writer-1", "copy.raw"));
        await Assert.That(abi.CountOf("fui_worker_start_string")).IsEqualTo(1);

        HostEvents.OnWorkerChunk(WorkerId(abi), [1, 2, 3, 4, 5, 6]);
        HostEvents.OnWorkerChunk(WorkerId(abi), [7, 8, 9, 10]);
        // The second chunk waits for the first write.
        await Assert.That(abi.CountOf("fui_file_writer_write_bytes")).IsEqualTo(1);
        HostEvents.OnWorkerMessage(WorkerId(abi), 0, "10");
        HostEvents.OnWorkerMessage(WorkerId(abi), 1, "done");
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_write_bytes"), Success, 6, 6, []);
        await Assert.That(abi.CountOf("fui_file_writer_write_bytes")).IsEqualTo(2);
        await Assert.That(abi.CountOf("fui_file_writer_finish")).IsEqualTo(0);
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_write_bytes"), Success, 4, 10, []);
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_finish"), Success, 10, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "copy.raw"));

        var writes = abi.Named("fui_file_writer_write_bytes");
        await Assert.That(((byte[])writes[0].Arguments[2]!).Length + " " + ((byte[])writes[1].Arguments[2]!).Length).IsEqualTo("6 4");
        await Assert.That(string.Join("|", events)).IsEqualTo("progress 10 copy.raw|completed 10 copy.raw done");
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
    }

    [Test]
    public async Task WithoutTheSavePickerSavingToAPickedFileFails()
    {
        var abi = TestRuntime.Start(new FileAbi { CapabilityBits = 0b000_1111 });
        var errors = new List<string>();

        Files.ProcessFileInWorker(Source()).Worker("workers/Files", "copy").SaveToPickedFile("copy.raw").OnError(e => errors.Add(e.Message)).Start();

        await Assert.That(string.Join("|", errors)).IsEqualTo("Worker file processing requires the native save picker.");
        await Assert.That(abi.CountOf("fui_file_create_writer") + abi.CountOf("fui_worker_start_string")).IsEqualTo(0);
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ClosingTheSavePickerFailsWithoutStartingTheWorker()
    {
        var abi = TestRuntime.Start(new FileAbi { CapabilityBits = AllCapabilities });
        var errors = new List<string>();
        Files.ProcessFileInWorker(Source()).Worker("workers/Files", "copy").SaveToPickedFile("copy.raw").OnError(e => errors.Add(e.Message)).Start();

        HostEvents.OnFileResult(abi.LastRequestId("fui_file_create_writer"), Cancelled, 0, 0, Encoding.UTF8.GetBytes("The user aborted a request."));
        await Task.Yield();

        await Assert.That(string.Join("|", errors)).IsEqualTo("The user aborted a request.");
        await Assert.That(abi.CountOf("fui_worker_start_string")).IsEqualTo(0);
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
    }

    [Test]
    public async Task AFailedWriteFailsTheRequestAndCancelsTheWorker()
    {
        var abi = TestRuntime.Start(new FileAbi { CapabilityBits = AllCapabilities });
        var events = new List<string>();
        Files.ProcessFileInWorker(Source()).Worker("workers/Files", "copy").SaveToPickedFile("copy.raw")
            .OnError(e => events.Add("error " + e.Message)).OnCompleted(_ => events.Add("completed")).Start();
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_create_writer"), Success, 0, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "writer-1", "copy.raw"));

        HostEvents.OnWorkerChunk(WorkerId(abi), [1, 2]);
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_write_bytes"), Failed, 0, 0, Encoding.UTF8.GetBytes("quota exceeded"));
        HostEvents.OnWorkerMessage(WorkerId(abi), 1, "done");

        await Assert.That(string.Join("|", events)).IsEqualTo("error quota exceeded");
        await Assert.That(abi.CountOf("fui_worker_cancel")).IsEqualTo(1);
        await Assert.That(abi.CountOf("fui_file_writer_finish")).IsEqualTo(0);
    }

    [Test]
    public async Task AWorkerFailureAndACancelEndTheRequestQuietly()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var events = new List<string>();
        Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").OnChunk(_ => events.Add("chunk")).OnError(e => events.Add("error " + e.Message)).Start();
        HostEvents.OnWorkerMessage(WorkerId(abi), 2, "out of memory");

        var cancelled = Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").OnChunk(_ => events.Add("chunk")).OnError(e => events.Add("error " + e.Message)).Start();
        cancelled.Cancel();
        HostEvents.OnWorkerChunk(WorkerId(abi), [1]);
        HostEvents.OnWorkerMessage(WorkerId(abi), 2, "cancelled");

        await Assert.That(string.Join("|", events)).IsEqualTo("error out of memory");
        await Assert.That(abi.CountOf("fui_worker_cancel")).IsEqualTo(1);
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ARequestNeedsAWorkerAndAnOutputAndStartsOnce()
    {
        TestRuntime.Start(new FileAbi());
        var noWorker = Files.ProcessFileInWorker(Source()).OnChunk(_ => { });
        var noOutput = Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash");
        var noChunks = Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").ChunkBytes(0).OnChunk(_ => { });
        var once = Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").OnChunk(_ => { }).Start();
        var disposed = Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").OnChunk(_ => { });
        disposed.Dispose();

        await Assert.That(() => noWorker.Start()).Throws<InvalidOperationException>();
        await Assert.That(() => noOutput.Start()).Throws<InvalidOperationException>();
        await Assert.That(() => noChunks.Start()).Throws<InvalidOperationException>();
        await Assert.That(() => once.Start()).Throws<InvalidOperationException>();
        await Assert.That(() => disposed.Start()).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task MountingANewRootStopsRequestsInFlight()
    {
        var abi = TestRuntime.Start(new FileAbi());
        Application.Mount(new FlexBox());
        var events = new List<string>();
        Files.ProcessFileInWorker(Source()).Worker("workers/Files", "hash").OnChunk(_ => events.Add("chunk")).Start();

        Application.Mount(new FlexBox());
        HostEvents.OnWorkerChunk(WorkerId(abi), [1]);

        await Assert.That(events.Count).IsEqualTo(0);
        await Assert.That(abi.ActiveFileShares.Count).IsEqualTo(0);
    }
}

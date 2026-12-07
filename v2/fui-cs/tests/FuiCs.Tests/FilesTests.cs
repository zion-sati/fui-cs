using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using FuiCs.Hosting;
using FuiCs.Testing;

using NetWasm.Browser;

using TUnit.Assertions;
using TUnit.Core;

namespace FuiCs.Tests;

/// <summary>A recording ABI with configurable file capabilities, which can answer a writer request inside the call.</summary>
internal sealed class FileAbi : RecordingFuiAbi
{
    public uint CapabilityBits { get; set; }

    public string? FailWriterCreationWith { get; set; }

    public override uint HostFileCapabilities()
    {
        base.HostFileCapabilities();
        return CapabilityBits;
    }

    public override void HostFileCreateWriter(uint requestId, string suggestedName, string mimeType, string fileExtension)
    {
        base.HostFileCreateWriter(requestId, suggestedName, mimeType, fileExtension);
        if (FailWriterCreationWith is { } message)
        {
            // The harness answers at once when the browser has no save picker.
            HostEvents.OnFileResult(requestId, 3, 0, 0, Encoding.UTF8.GetBytes(message));
        }
    }

    public uint LastRequestId(string name) => (uint)this.Named(name)[^1].Arguments[0]!;
}

/// <summary>The host's file payloads, written as the managed harness writes them.</summary>
internal static class FilePayloads
{
    public static byte[] Picked(params string[] ids)
    {
        var bytes = new List<byte>();
        AddUInt32(bytes, (uint)ids.Length);
        foreach (var id in ids)
        {
            AddText(bytes, id);
            bytes.AddRange(new byte[16]);
            AddText(bytes, "name of " + id);
            AddText(bytes, "text/plain");
        }
        return [.. bytes];
    }

    public static byte[] Writer(FileSaveMode mode, string first, string? second = null)
    {
        var bytes = new List<byte>();
        AddUInt32(bytes, (uint)mode);
        AddText(bytes, first);
        if (second is not null)
        {
            AddText(bytes, second);
        }
        return [.. bytes];
    }

    public static void AddUInt32(List<byte> bytes, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    public static void AddText(List<byte> bytes, string text)
    {
        var encoded = Encoding.UTF8.GetBytes(text);
        AddUInt32(bytes, (uint)encoded.Length);
        bytes.AddRange(encoded);
    }
}

public sealed class FilesTests
{
    private const uint Success = 1;
    private const uint Cancelled = 2;
    private const uint Failed = 3;

    private static BrowserFile TextFile(string name, string text) => BrowserFile.FromBytes(name, Encoding.UTF8.GetBytes(text), "text/plain");

    private static async Task<Exception?> FailureOf(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    [Test]
    public async Task CapabilitiesComeFromTheHostsBits()
    {
        var abi = TestRuntime.Start(new FileAbi { CapabilityBits = 0b000_1111 });

        var basic = Files.Capabilities;
        abi.CapabilityBits = 0b111_1111;
        var full = Files.Capabilities;

        await Assert.That(basic.CanPickOpen && basic.CanRead && basic.CanSave && basic.CanReadChunks).IsTrue();
        await Assert.That(basic.CanWriteChunks || basic.CanUseNativeSavePicker || basic.CanProcessInWorkerToPickedFile).IsFalse();
        await Assert.That(full.CanWriteChunks && full.CanUseNativeSavePicker && full.CanProcessInWorkerToPickedFile).IsTrue();
    }

    [Test]
    public async Task PickingReturnsTheHostsStoredFilesForThePickedIds()
    {
        var abi = TestRuntime.Start(new FileAbi());
        abi.StoredFiles["picked-file-1"] = TextFile("notes.txt", "hello");
        abi.StoredFiles["picked-file-2"] = TextFile("todo.txt", "world!");

        var pick = Files.Open().Accept(".txt").Multiple().PickAsync();
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_pick"), Success, 0, 0, FilePayloads.Picked("picked-file-1", "missing", "picked-file-2"));
        var files = await pick;

        await Assert.That(abi.Named("fui_file_pick")[0].Arguments[1]).IsEqualTo((object)".txt");
        await Assert.That(abi.Named("fui_file_pick")[0].Arguments[2] is true).IsTrue();
        await Assert.That(files.Count).IsEqualTo(2);
        await Assert.That(files[0].Name + " " + files[0].Size + "|" + files[1].Name + " " + files[1].Size).IsEqualTo("notes.txt 5|todo.txt 6");
    }

    [Test]
    public async Task AClosedPickerCancelsWithTheHostsMessage()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var pick = Files.Open().PickAsync();

        HostEvents.OnFileResult(abi.LastRequestId("fui_file_pick"), Cancelled, 0, 0, Encoding.UTF8.GetBytes("File picker cancelled."));
        var failure = await FailureOf(pick);

        await Assert.That(failure is OperationCanceledException).IsTrue();
        await Assert.That(failure!.Message).IsEqualTo("File picker cancelled.");
    }

    [Test]
    public async Task SavingTextSendsTheRequestAndReturnsTheSavedFile()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var save = Files.Save().SuggestedName("notes").MimeType("text/plain").FileExtension(".txt").SaveTextAsync("hëllo");

        var call = abi.Named("fui_file_save_text")[0].Arguments;
        HostEvents.OnFileResult((uint)call[0]!, Success, 6, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "notes.txt"));
        var saved = await save;

        await Assert.That(string.Join("|", call[1], call[2], call[3], call[4])).IsEqualTo("notes|text/plain|.txt|hëllo");
        await Assert.That(saved).IsEqualTo(new FileSaveResult("notes.txt", FileSaveMode.NativePicker, 6));
    }

    [Test]
    public async Task AFailedSaveFaultsWithTheHostsMessage()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var save = Files.Save().SaveBytesAsync([1, 2, 3]);

        HostEvents.OnFileResult(abi.LastRequestId("fui_file_save_bytes"), Failed, 0, 0, Encoding.UTF8.GetBytes("disk full"));
        var failure = await FailureOf(save);

        await Assert.That(failure is IOException).IsTrue();
        await Assert.That(failure!.Message).IsEqualTo("disk full");
    }

    [Test]
    public async Task AWriterWritesChunksToItsFileAndFinishes()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var creation = Files.Save().SuggestedName("out.bin").CreateWriterAsync();
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_create_writer"), Success, 0, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "writer-7", "out.bin"));
        var writer = await creation;

        var write = writer.WriteBytesChunkAsync([1, 2, 3, 4]);
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_write_bytes"), Success, 4, 4, []);
        var text = writer.WriteTextChunkAsync("ab");
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_write_text"), Success, 2, 6, []);
        var finish = writer.FinishAsync();
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_writer_finish"), Success, 6, 0, FilePayloads.Writer(FileSaveMode.NativePicker, "out.bin"));

        await Assert.That(writer.FileName + " " + writer.Mode).IsEqualTo("out.bin NativePicker");
        await Assert.That(await write).IsEqualTo(new FileWriteProgress(4, 4));
        await Assert.That(await text).IsEqualTo(new FileWriteProgress(2, 6));
        await Assert.That(await finish).IsEqualTo(new FileSaveResult("out.bin", FileSaveMode.NativePicker, 6));
        await Assert.That(abi.Named("fui_file_writer_finish")[0].Arguments[1]).IsEqualTo((object)"writer-7");
    }

    [Test]
    public async Task AHostThatFailsInsideTheCallStillCompletesTheRequest()
    {
        TestRuntime.Start(new FileAbi { FailWriterCreationWith = "Chunked file writers require the native save picker." });

        var failure = await FailureOf(Files.Save().CreateWriterAsync());

        await Assert.That(failure is IOException).IsTrue();
        await Assert.That(failure!.Message).IsEqualTo("Chunked file writers require the native save picker.");
    }

    [Test]
    public async Task CancellingAbandonsTheRequestAndIgnoresALateResult()
    {
        var abi = TestRuntime.Start(new FileAbi());
        using var cancellation = new CancellationTokenSource();
        var pick = Files.Open().PickAsync(cancellation.Token);

        await cancellation.CancelAsync();
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_pick"), Success, 0, 0, FilePayloads.Picked());

        await Assert.That(pick.IsCanceled).IsTrue();
    }

    [Test]
    public async Task MountingANewRootAbandonsRequestsInFlight()
    {
        var abi = TestRuntime.Start(new FileAbi());
        Application.Mount(new FlexBox());
        var save = Files.Save().SaveTextAsync("late");

        Application.Mount(new FlexBox());
        HostEvents.OnFileResult(abi.LastRequestId("fui_file_save_text"), Success, 4, 0, FilePayloads.Writer(FileSaveMode.Download, "late.txt"));

        await Assert.That(save.IsCanceled).IsTrue();
    }

    [Test]
    public async Task ATruncatedPayloadFaultsTheRequest()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var save = Files.Save().SaveTextAsync("x");

        HostEvents.OnFileResult(abi.LastRequestId("fui_file_save_text"), Success, 1, 0, [1, 0]);

        await Assert.That(await FailureOf(save) is FormatException).IsTrue();
    }

    [Test]
    public async Task TryGetFileAsksTheHostForTheId()
    {
        var abi = TestRuntime.Start(new FileAbi());
        abi.StoredFiles["external-drop-3"] = TextFile("dropped.txt", "abc");

        await Assert.That(Files.TryGetFile("external-drop-3")?.Name).IsEqualTo("dropped.txt");
        await Assert.That(Files.TryGetFile("external-drop-4")).IsNull();
    }
}

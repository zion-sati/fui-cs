using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using FuiCs.Hosting;
using FuiCs.Workers;
using FuiCs.Workers.Hosting;

using NetWasm.Browser;

using TUnit.Assertions;
using TUnit.Core;

namespace FuiCs.Tests;

public sealed class WorkerFileTests
{
    /// <summary>A worker host whose page shares files by token and records the job's output chunks.</summary>
    private sealed class FileHost : IWorkerHost
    {
        public Dictionary<string, BrowserFile> Shared { get; } = [];

        public List<string> Log { get; } = [];

        public void ReportProgress(string progress) => Log.Add("progress " + progress);

        public Task<string> FetchAsync(uint requestId, string method, string url, string headers, byte[] body) =>
            throw new NotSupportedException();

        public void CancelFetch(uint requestId)
        {
        }

        public Task<BrowserFile> ReceiveFileAsync(string token, CancellationToken cancellationToken) =>
            Shared.TryGetValue(token, out var file) ? Task.FromResult(file) : Task.FromCanceled<BrowserFile>(new CancellationToken(true));

        public void WriteChunk(byte[] bytes) => Log.Add("chunk " + Encoding.UTF8.GetString(bytes));
    }

    private static async Task<string> Run(FileHost host, string input, Func<string, Task> job)
    {
        try
        {
            var result = await WorkerHosting.Run(host, () =>
            {
                var entries = new WorkerEntries();
                entries.Add("job", job);
                return entries;
            }, "job", input);
            host.Log.Add("complete " + result);
        }
        catch (WorkerJobException exception)
        {
            host.Log.Add("fail " + exception.Message);
        }
        return string.Join("|", host.Log);
    }

    /// <summary>Copies the file in chunks of the page's size, upper-cased, reporting the bytes processed.</summary>
    private static async Task UpperCaseCopy(string input)
    {
        using var file = await WorkerFile.ReceiveAsync(input);
        using var stream = file.File.OpenReadStream();
        var buffer = new byte[file.ChunkBytes];
        var processed = 0L;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            file.WriteChunk(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(buffer, 0, read).ToUpperInvariant()));
            processed += read;
            WorkerRuntime.ReportProgress(processed + " of " + file.File.Size);
        }
        file.WriteChunk([]);
        WorkerRuntime.Complete(file.File.Name);
    }

    [Test]
    public async Task AJobReceivesTheSharedFileAndWritesItsOutputInChunks()
    {
        var host = new FileHost();
        host.Shared["share-1"] = BrowserFile.FromBytes("notes.txt", Encoding.UTF8.GetBytes("abcdefg"));

        var log = await Run(host, "fui-file\n3\nshare-1", UpperCaseCopy);

        await Assert.That(log).IsEqualTo("chunk ABC|progress 3 of 7|chunk DEF|progress 6 of 7|chunk G|progress 7 of 7|complete notes.txt");
    }

    [Test]
    public async Task TheInputAPageRequestSendsReachesTheJob()
    {
        var abi = TestRuntime.Start(new FileAbi());
        var source = BrowserFile.FromBytes("notes.txt", Encoding.UTF8.GetBytes("hi"));
        using var request = Files.ProcessFileInWorker(source).Worker("workers/Files", "job").ChunkBytes(1).OnChunk(_ => { }).Start();
        var input = (string)abi.Named("fui_worker_start_string")[0].Arguments[3]!;
        var host = new FileHost();
        host.Shared[(string)abi.Named("fui_share_file")[0].Arguments[1]!] = source;

        var log = await Run(host, input, UpperCaseCopy);

        await Assert.That(log).IsEqualTo("chunk H|progress 1 of 2|chunk I|progress 2 of 2|complete notes.txt");
    }

    [Test]
    public async Task AnInputNotFromAFileRequestFailsTheJob()
    {
        var log = await Run(new FileHost(), "plain input", UpperCaseCopy);

        await Assert.That(log).IsEqualTo("fail The worker job's input is not from a FileWorkerProcessRequest.");
    }
}

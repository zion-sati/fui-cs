# IWorkerHost

interface in `FuiCs.Workers`

The worker's side of the page link, which the worker project's generated exports provide.

## Methods

- `CancelFetch(uint)`: Aborts the fetch `requestId`, whose task then faults.
- `FetchAsync(uint, string, string, string, byte[])`: Sends a fetch; the result is "ok\nstatus\nstatusText\nurl" and a failure faults the task.
- `ReceiveFileAsync(string, CancellationToken)`: Receives the browser file the page shared under `token`.
- `ReportProgress(string)`: Sends a progress report to the page.
- `WriteChunk(byte[])`: Sends a chunk of the job's output to the page.

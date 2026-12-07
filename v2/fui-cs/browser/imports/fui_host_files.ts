// JSImport module `fui_host_files`: the browser `File` behind a file id the harness gave the app (a picked file, or a
// file dropped on the canvas), which fui-cs wraps as NetWasm.Browser's BrowserFile.

import { tier3Bridge } from '../tier3-contract.ts';

export function fui_get_stored_file(fileId: string): File | null {
  return tier3Bridge().host.getStoredFile(fileId) ?? null;
}

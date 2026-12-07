import { expect, test, type Page } from '@playwright/test';

import { debugNodes, hostNode, labelStartingWith, pointIn, screenshotPath, serveApp, waitForReady } from './support.js';

const baseUrl = serveApp();
const route = '/v2/fui-cs/demo/advanced-controls/';

async function openRoute(page: Page): Promise<string[]> {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push(message.text());
  });
  // Tall enough that every section is on screen.
  await page.setViewportSize({ width: 1280, height: 6000 });
  await page.goto(`${baseUrl()}${route}`);
  await waitForReady(page);
  await expect.poll(async () => await labelStartingWith(page, 'Worker status: ')).not.toBeNull();
  return errors;
}

/** Clicks the center of the node whose semantic label is `label`. */
async function clickLabel(page: Page, label: string): Promise<void> {
  const node = (await debugNodes(page)).find((candidate) => candidate.semanticLabel === label);
  if (node === undefined) throw new Error(`No node is labelled "${label}".`);
  const canvas = await page.locator('#fui-canvas').boundingBox();
  if (canvas === null) throw new Error('Expected the fui-cs canvas.');
  await page.mouse.click(canvas.x + node.bounds.x + (node.bounds.width / 2), canvas.y + node.bounds.y + (node.bounds.height / 2));
}

/** Drags `todo.txt` (10 bytes of text) in from outside the page and drops it on the external drop target. */
async function dropTodoFile(page: Page): Promise<void> {
  const point = await pointIn(page, 'external-drop-target');
  const dataTransfer = await page.evaluateHandle(() => {
    const value = new DataTransfer();
    value.items.add(new File(['todo: ship'], 'todo.txt', { type: 'text/plain' }));
    return value;
  });
  const canvas = page.locator('#fui-canvas');
  const init = { bubbles: true, cancelable: true, clientX: point.x, clientY: point.y, dataTransfer };
  await canvas.dispatchEvent('dragenter', init);
  await canvas.dispatchEvent('dragover', init);
  await expect.poll(async () => await labelStartingWith(page, 'External drop status: ')).toContain('hovering 1 file');
  await canvas.dispatchEvent('drop', init);
  await dataTransfer.dispose();
  await expect.poll(async () => await labelStartingWith(page, 'External drop status: ')).toContain('dropped 1 file');
}

/** The vertical offset of the animation sample's scroll box. */
async function animationScrollOffset(page: Page): Promise<number> {
  const nodes = await debugNodes(page);
  const box = nodes.find((node) => node.nodeId === 'advanced-controls:animation-scroll');
  const view = nodes.find((node) => node.handle === box?.scroll.scrollProxyTargetHandle) ?? box;
  return Math.round((view?.scroll as unknown as { offsetY: number } | undefined)?.offsetY ?? -1);
}

test.describe('Advanced controls route', () => {
  test('the route page shows its sections in the reference\'s order', async ({ page }) => {
    const errors = await openRoute(page);

    await expect.poll(async () => await page.title()).toBe('EffinDOM FUI-CS Demo • Advanced controls');
    expect(await labelStartingWith(page, 'Current route: ')).toBe(`Current route: ${route}`);
    // The TextArea section's title repeats the route's, so its description marks it.
    const titles = ['Configure a TextArea live to explore wrapping, read-only mode, scrollbar policy, line height, font family, and visibility.', 'Transitions + scroll surfaces', 'Drag-and-drop reorder / Custom control', 'ProgressBar + Worker sample', 'Online Fetch sample', 'Static rich text', 'App-authored custom fonts', 'Auto sizing', 'External file drop'];
    const positions = [];
    for (const title of titles) {
      const node = (await debugNodes(page)).find((candidate) => candidate.semanticLabel === title);
      expect(node, title).toBeDefined();
      positions.push(node?.bounds.y ?? 0);
    }
    expect([...positions].sort((a, b) => a - b)).toEqual(positions);
    await page.screenshot({ path: screenshotPath('fui-cs-advanced-controls.png') });
    expect(errors).toEqual([]);
  });

  test('the preview card transitions, and the samples scroll smoothly to each target', async ({ page }) => {
    await openRoute(page);

    await clickLabel(page, 'Emphasize preview card');
    await expect.poll(async () => await labelStartingWith(page, 'Preview state: ')).toBe('Preview state: emphasized • Transition slots: bgColor + opacity');
    expect((await debugNodes(page)).some((node) => node.semanticLabel === 'Emphasized transition target')).toBe(true);

    await clickLabel(page, 'Scroll to 13th sample');
    await expect.poll(async () => await animationScrollOffset(page)).toBe(960);
    expect(await labelStartingWith(page, 'Smooth scroll target: ')).toBe('Smooth scroll target: final • API: scrollToAnimated(0, offset, cubicOut) • scrollContentSize(-1, 1680)');
    // The logical tail lies past the mounted rows: scrollContentSize extends the range to it.
    await clickLabel(page, 'Scroll to logical tail');
    await expect.poll(async () => await animationScrollOffset(page)).toBe(1400);
    await clickLabel(page, 'Scroll to first sample');
    await expect.poll(async () => await animationScrollOffset(page)).toBe(0);
  });

  test('the prime worker reports progress and completes, and a cancel stops it at its next yield', async ({ page }) => {
    await openRoute(page);
    expect(await labelStartingWith(page, 'Worker status: ')).toBe('Worker status: idle • Progress: 0%');

    await clickLabel(page, 'Start prime worker');
    await expect.poll(async () => await labelStartingWith(page, 'Prime search progress: ')).not.toBeNull();
    await expect.poll(async () => await labelStartingWith(page, 'Worker status: '), { timeout: 15_000 }).toBe('Worker status: complete • Progress: 100%');
    expect(Number((await labelStartingWith(page, 'Largest prime after 5s: '))?.split(': ')[1])).toBeGreaterThan(1_000);

    await clickLabel(page, 'Start prime worker');
    await expect.poll(async () => await labelStartingWith(page, 'Worker status: running')).not.toBeNull();
    await clickLabel(page, 'Cancel prime worker');
    await expect.poll(async () => await labelStartingWith(page, 'Worker status: '), { timeout: 15_000 }).toMatch(/^Worker status: cancelled • Progress: \d+%$/);
    expect(await labelStartingWith(page, 'Prime search cancelled after yielding at ')).toMatch(/^Prime search cancelled after yielding at \d+%\.$/);
    expect(await hostNode(page, 'advanced-controls:animation-scroll')).not.toBeNull();
  });

  test('the external drop target accepts a file dragged in from outside the page', async ({ page }) => {
    const errors = await openRoute(page);
    expect(await labelStartingWith(page, 'External drop status: ')).toBe('External drop status: idle');

    await dropTodoFile(page);

    expect(await labelStartingWith(page, 'External drop items: ')).toBe('External drop items: todo.txt (file, text/plain, 10 bytes)');
    expect(errors).toEqual([]);
  });

  test('a dropped file is copied through the worker into the picked file', async ({ page }) => {
    // A save picker that keeps what is written, so the copy can be read back.
    await page.addInitScript(() => {
      const saved = window as Window & { __copiedText?: string; __copiedName?: string };
      Object.assign(window, {
        showSaveFilePicker: (options?: { suggestedName?: string }) => {
          const chunks: Uint8Array[] = [];
          const name = options?.suggestedName ?? 'copy.txt';
          return Promise.resolve({
            name,
            createWritable: () => Promise.resolve({
              async write(data: string | ArrayBuffer | ArrayBufferView | Blob) {
                chunks.push(typeof data === 'string' ? new TextEncoder().encode(data)
                  : data instanceof Blob ? new Uint8Array(await data.arrayBuffer())
                    : data instanceof ArrayBuffer ? new Uint8Array(data)
                      : new Uint8Array(data.buffer.slice(data.byteOffset, data.byteOffset + data.byteLength)));
              },
              close() {
                const merged = new Uint8Array(chunks.reduce((total, chunk) => total + chunk.length, 0));
                let offset = 0;
                for (const chunk of chunks) {
                  merged.set(chunk, offset);
                  offset += chunk.length;
                }
                saved.__copiedText = new TextDecoder().decode(merged);
                saved.__copiedName = name;
                return Promise.resolve();
              },
              abort: () => Promise.resolve(),
            }),
          });
        },
      });
    });
    const errors = await openRoute(page);
    expect(await labelStartingWith(page, 'File bridge capabilities: ')).toContain('worker-process-save=yes');

    await dropTodoFile(page);
    await clickLabel(page, 'Save dropped file copy');

    // djb2 of "todo: ship", as the reference's worker computes it.
    await expect.poll(async () => await labelStartingWith(page, 'External drop status: '), { timeout: 15_000 })
      .toBe('External drop status: worker copied 10 bytes to todo-copy.txt. — hash: {"hash":3228777929,"algo":"djb2","bytes":10}');
    expect(await page.evaluate(() => (window as Window & { __copiedText?: string }).__copiedText)).toBe('todo: ship');
    expect(await page.evaluate(() => (window as Window & { __copiedName?: string }).__copiedName)).toBe('todo-copy.txt');
    expect(errors).toEqual([]);
  });
});

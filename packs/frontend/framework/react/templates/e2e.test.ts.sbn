import { execFileSync } from 'node:child_process';
import { readdirSync } from 'node:fs';
import { createRequire } from 'node:module';
import { expect, test } from 'vitest';

// CI runs the end-to-end tests of the modules a pull request changes, found by their tags, so a test without one would
// run on the default branch alone. Paths are relative to web/app, where Vitest runs.

interface Suite {
  suites?: Suite[];
  specs: { file: string; title: string; tags: string[] }[];
}

/** Every test Playwright would run, listed without a browser or the application. */
function endToEndTests(): Suite['specs'] {
  const playwright = createRequire(import.meta.url).resolve('@playwright/test/cli');
  const options = ['test', '--list', '--reporter=json', '--pass-with-no-tests'];
  const list = execFileSync(process.execPath, [playwright, ...options], { encoding: 'utf8' });
  const specsOf = (suite: Suite): Suite['specs'] => [...suite.specs, ...(suite.suites ?? []).flatMap(specsOf)];
  return (JSON.parse(list) as { suites: Suite[] }).suites.flatMap(specsOf);
}

/** A tag or a module's folder without its hyphens and case: @order-management is src/Modules/OrderManagement. */
const plain = (name: string) => name.replaceAll('-', '').toLowerCase();

test('every end-to-end test is tagged with the module it exercises, or @app', { timeout: 60_000 }, () => {
  const known = new Set(['app', ...readdirSync('../../src/Modules').map(plain)]);

  const wrong = endToEndTests().flatMap(({ file, title, tags }) => {
    const unknown = tags.filter((tag) => !known.has(plain(tag))).map((tag) => `@${tag}`);
    if (tags.length > 0 && unknown.length === 0) {
      return [];
    }
    return [`${file}: ${title}: ${tags.length === 0 ? 'no tag' : `${unknown.join(', ')} is no module`}`];
  });

  expect(wrong, "give the test { tag: '@<module>' } for each module it exercises, or { tag: '@app' }").toEqual([]);
});

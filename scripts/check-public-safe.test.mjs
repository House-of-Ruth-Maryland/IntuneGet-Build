import test from 'node:test';
import assert from 'node:assert/strict';
import { scan } from './check-public-safe.mjs';

// Strings are built here so this file never holds a real-looking value.
const kinds = (file, text) => scan(file, text).map((f) => f.kind);

test('clean notes pass', () => {
  assert.deepEqual(scan('docs/a.md', 'Use <registry>.azurecr.io/intuneget and person@example.test.\n'), []);
});

test('flags a registry address, a staff email and an internal host', () => {
  assert.ok(kinds('README.md', 'image ' + 'acme' + '.azurecr' + '.io/app').includes('registry address'));
  assert.ok(kinds('README.md', 'mail ' + 'someone' + '@' + 'hruthmd' + '.org').includes('staff or real email'));
  assert.ok(kinds('README.md', 'see ' + 'portal' + '.hruthmd' + '.org').includes('internal host name'));
});

test('allows the public help address and example hosts', () => {
  assert.deepEqual(scan('README.md', 'https://support.hruthmd.org and example-team.cloudflareaccess.com'), []);
});

test('flags tokens, keys and real-looking IDs outside patches', () => {
  assert.ok(kinds('a.sh', 'x=' + 'ghp_' + 'a'.repeat(30)).includes('token'));
  assert.ok(kinds('a.sh', '-----BEGIN ' + 'PRIVATE KEY-----').includes('private key or certificate'));
  assert.ok(kinds('a.md', 'id 3f9c2a7e-51b4-4d1e-8a60-7c2b9e0d4f15').includes('ID (GUID) that is not an obvious placeholder'));
  assert.deepEqual(scan('a.md', 'id 00000000-0000-0000-0000-000000000000'), []);
});

test('patches are checked on added lines only and skip GUID fixtures', () => {
  const guid = '3f9c2a7e-51b4-4d1e-8a60-7c2b9e0d4f15';
  assert.deepEqual(scan('patches/x.patch', `+const id = '${guid}';\n`), []);
  assert.deepEqual(scan('patches/x.patch', '-mail ' + 'a' + '@' + 'hruthmd' + '.org\n'), []);
  assert.ok(kinds('patches/x.patch', '+mail ' + 'a' + '@' + 'hruthmd' + '.org\n').includes('staff or real email'));
});

test('keeps server and access design out of public notes', () => {
  assert.ok(kinds('CLAUDE.md', 'Add a Cloudflare Access ' + 'bypass ' + 'for this path').includes('access or security design note'));
  assert.ok(kinds('docs/x.md', 'see /opt/' + 'intuneget/.env.local').includes('server path'));
  assert.deepEqual(scan('patches/x.patch', '+// bypass the cache\n'), []);
});

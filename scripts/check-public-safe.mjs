#!/usr/bin/env node
// This repo is public. Fails when a tracked file holds something that must stay private:
// keys and tokens, real addresses and IDs, staff emails, and server or access design notes.
// Prints file, line and the kind of finding, never the matched text. No packages.
//
//   node scripts/check-public-safe.mjs [<repo root>]
//
// Patch files are checked on their added lines only, and not for GUIDs (tests use fixtures).
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const root = process.argv[2] || '.';

const GUID = /\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;
const isPlaceholderGuid = (g) => new Set(g.replace(/-/g, '').toLowerCase()).size <= 6;

const everywhere = [
  ['private key or certificate', /-----BEGIN [A-Z ]*(PRIVATE KEY|CERTIFICATE)-----/],
  ['token', /\b(ghp|gho|ghs|ghu|ghr|github_pat)_[A-Za-z0-9_]{20,}|\bxox[baprs]-[A-Za-z0-9-]{10,}|\bAKIA[0-9A-Z]{16}\b|\beyJ[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{15,}\./],
  ['storage key or signed URL', /(AccountKey=|SharedAccessSignature|[?&]sig=)[A-Za-z0-9%+/=]{20,}/],
  ['secret value', /\b(password|passwd|client_secret|api[_-]?key|access[_-]?token)\b["']?\s*[:=]\s*["']?(?!\$\{|<|%s)[A-Za-z0-9/+_-]{20,}/i],
  ['registry address', /\b[a-z0-9][a-z0-9-]*\.azurecr\.io\b/i],
  ['staff or real email', /[A-Za-z0-9._%+-]+@(?!example\.(test|invalid|com)\b|users\.noreply\.github\.com|noreply\.|[a-z.-]*\.example\b|intune-self-test\.service|[a-z-]+\.service\b|hooks\.example|vendor\.example)[A-Za-z0-9.-]+\.[a-z]{2,}/i],
  ['internal host name', /(?<![A-Za-z0-9-])(?!support\.|alerts\.|x\.|other\.|example-team\.)[a-z0-9-]+\.(hruthmd\.org|houseofruthmaryland\.sharepoint\.com|onmicrosoft\.com|cloudflareaccess\.com|trycloudflare\.com)\b/i],
  ['subscription or resource group path', /\/subscriptions\/[0-9a-f-]{36}|resourceGroups\/[A-Za-z0-9_-]+/i],
  ['personal path', /\/Users\/[A-Za-z0-9._-]+|C:\\Users\\[A-Za-z0-9._-]+/],
];

// Files only for notes and scripts, not patches (patches carry code and test fixtures).
const notesOnly = [
  ['public IP address', /(?<![\d.])(?!127\.|0\.|10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|169\.254\.169\.254|192\.0\.2\.|198\.51\.100\.|203\.0\.113\.|255\.)(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])/],
];
// Server, access and security design belongs in HRM's private IT notes.
const designNotes = [
  ['access or security design note', /\b(access bypass|bypass (application|policy|for)|service auth|known gap|unfixed|not fixed yet)\b/i],
  ['server path', /\/opt\/intuneget|\/etc\/intuneget|\/var\/lib\/docker|\/etc\/default\/intuneget/],
];
const designFiles = (f) => /^(CLAUDE\.md|README\.md|CHANGELOG\.md|docs\/.*\.md)$/.test(f);

const isBinary = (f) => /\.(png|jpe?g|gif|ico|webp|pdf|svg|woff2?|zip|gz)$/i.test(f);

export function scan(file, text) {
  const findings = [];
  const isPatch = file.endsWith('.patch');
  const lines = text.split('\n');
  lines.forEach((line, i) => {
    if (isPatch) {
      if (!line.startsWith('+') || line.startsWith('+++')) return;
    }
    // Common Controls uses a four-part assembly version, not a network address.
    const inspected = file === 'companion/Ui/app.manifest' && line.includes('name="Microsoft.Windows.Common-Controls"')
      ? line.replace('version="6.0.0.0"', '')
      : line;
    const rules = [...everywhere, ...(isPatch ? [] : notesOnly), ...(designFiles(file) ? designNotes : [])];
    for (const [kind, re] of rules) {
      if (re.test(inspected)) findings.push({ file, line: i + 1, kind });
    }
    if (!isPatch) {
      for (const m of line.matchAll(GUID)) {
        // Public Windows SDK constant WINTRUST_ACTION_GENERIC_VERIFY_V2.
        const isWinTrustAction = file === 'companion/Shared/Windows.cs' &&
          m[0].toLowerCase() === '00aac56b-cd44-11d0-8cc2-00c04fc295ee';
        if (!isWinTrustAction && !isPlaceholderGuid(m[0])) findings.push({ file, line: i + 1, kind: 'ID (GUID) that is not an obvious placeholder' });
      }
    }
  });
  return findings;
}

function main() {
  const files = execFileSync('git', ['-C', root, 'ls-files', '-z'], { encoding: 'utf8' }).split('\0').filter(Boolean);
  const all = [];
  for (const f of files) {
    if (isBinary(f) || f === 'scripts/check-public-safe.mjs' || f === 'scripts/check-public-safe.test.mjs') continue;
    let text;
    try { text = readFileSync(join(root, f), 'utf8'); } catch { continue; }
    all.push(...scan(f, text));
  }
  if (all.length === 0) {
    console.log(`Public safety check passed: ${files.length} tracked files scanned.`);
    return;
  }
  console.error('Public safety check failed. This repo is public; move or remove these (kinds only, values are never printed):');
  for (const x of all) console.error(`  ${x.file}:${x.line}  ${x.kind}`);
  process.exit(1);
}

import { fileURLToPath } from 'node:url';
if (process.argv[1] === fileURLToPath(import.meta.url)) main();

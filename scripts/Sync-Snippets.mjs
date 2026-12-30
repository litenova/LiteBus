#!/usr/bin/env node
// Synchronizes or checks <!-- snippet-source: path#id --> fenced C# code blocks in docs/
// against // <docs-snippet id> ... // </docs-snippet> regions in compiled sample files.
//
// Usage:
//   node scripts/Sync-Snippets.mjs          # updates stale blocks in place
//   node scripts/Sync-Snippets.mjs --check  # exits 1 if any block is stale or missing

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const docsRoot = path.join(repoRoot, 'docs');
const excludedDirs = new Set(['archive', 'maintainers']);
const excludedFiles = new Set(['changelog.md', 'CONTEXT.md']);
const checkOnly = process.argv.includes('--check');

function walkMarkdown(dir) {
  const results = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      if (dir === docsRoot && excludedDirs.has(entry.name)) continue;
      results.push(...walkMarkdown(full));
    } else if (
      entry.isFile() &&
      entry.name.endsWith('.md') &&
      !(dir === docsRoot && excludedFiles.has(entry.name))
    ) {
      results.push(full);
    }
  }
  return results.sort();
}

function normalizeSnippet(content) {
  const lines = content.replace(/\r/g, '').split('\n');
  while (lines.length > 0 && lines[0].trim() === '') lines.shift();
  while (lines.length > 0 && lines[lines.length - 1].trim() === '') lines.pop();
  const indents = lines
    .filter((line) => line.trim() !== '')
    .map((line) => line.match(/^\s*/)[0].length);
  const common = indents.length === 0 ? 0 : Math.min(...indents);
  return lines.map((line) => (line.length >= common ? line.slice(common) : line)).join('\n');
}

function readSourceSnippet(relativePath, snippetId) {
  const fullPath = path.resolve(repoRoot, relativePath);
  if (!fullPath.startsWith(repoRoot + path.sep) || !fs.existsSync(fullPath)) {
    throw new Error(`Snippet source does not exist: '${relativePath}'.`);
  }
  const lines = fs.readFileSync(fullPath, 'utf8').replace(/\r/g, '').split('\n');
  const startMarker = `// <docs-snippet ${snippetId}>`;
  const endMarker = '// </docs-snippet>';
  let start = -1;
  let end = -1;
  for (let i = 0; i < lines.length; i++) {
    const trimmed = lines[i].trim();
    if (trimmed === startMarker) {
      start = i + 1;
    } else if (start >= 0 && trimmed === endMarker) {
      end = i;
      break;
    }
  }
  if (start < 0 || end < start) {
    throw new Error(`Snippet '${snippetId}' was not found in '${relativePath}'.`);
  }
  return normalizeSnippet(lines.slice(start, end).join('\n'));
}

const snippetPattern =
  /(<!--\s*snippet-source:\s*([^#\s]+)#([A-Za-z0-9_-]+)\s*-->\s*```csharp\r?\n)([\s\S]*?)(\r?\n```)/g;

let totalSnippets = 0;
let updatedFiles = 0;
const failures = [];

for (const file of walkMarkdown(docsRoot)) {
  const relFile = path.relative(repoRoot, file).replaceAll('\\', '/');
  const original = fs.readFileSync(file, 'utf8');
  let changed = false;

  const updated = original.replace(
    snippetPattern,
    (match, prefix, sourceRel, snippetId, code, suffix, offset) => {
      const before = original.slice(0, offset);
      const precedingFences = (before.match(/^\s*(?:`{3,}|~{3,})/gm) || []).length;
      if (precedingFences % 2 !== 0) {
        return match;
      }
      totalSnippets += 1;
      try {
        const expected = readSourceSnippet(sourceRel, snippetId);
        const actual = normalizeSnippet(code);
        if (actual !== expected) {
          if (checkOnly) {
            failures.push(`${relFile}: snippet '${snippetId}' is stale relative to '${sourceRel}'.`);
            return match;
          }
          changed = true;
          return `${prefix}${expected}${suffix}`;
        }
      } catch (error) {
        failures.push(`${relFile}: ${error.message}`);
      }
      return match;
    },
  );

  if (changed && !checkOnly) {
    fs.writeFileSync(file, updated);
    updatedFiles += 1;
  }
}

if (failures.length > 0) {
  for (const failure of failures) {
    console.error(failure);
  }
  process.exitCode = 1;
} else if (checkOnly) {
  console.log(`All ${totalSnippets} compiled snippets match their source files.`);
} else {
  console.log(`Synced ${totalSnippets} compiled snippets (${updatedFiles} file(s) updated).`);
}

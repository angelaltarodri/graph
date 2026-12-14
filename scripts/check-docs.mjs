import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join, dirname, resolve, relative, basename } from 'node:path';
import { pathToFileURL } from 'node:url';

export function check(root) {
  const issues = [],
    items = new Map();
  const collect = (dir) =>
    readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
      if (entry.name === 'private' || entry.isSymbolicLink()) return [];
      const path = join(dir, entry.name);
      return entry.isDirectory() ? collect(path) : entry.name.endsWith('.md') ? [path] : [];
    });
  for (const file of [join(root, 'README.md'), join(root, 'AGENTS.md'), ...collect(join(root, 'docs'))]) {
    const content = readFileSync(file, 'utf8').replace(/```[\s\S]*?```/g, '');
    const label = relative(root, file);
    for (const [, link] of content.matchAll(/\]\(([^)]+)\)/g)) {
      if (/^(https?:|mailto:)/.test(link)) continue;
      const [path, anchor] = link.split('#');
      const target = path ? resolve(dirname(file), path) : file;
      if (
        relative(root, target).startsWith('..') ||
        !existsSync(target) ||
        relative(root, target).startsWith('docs/private/')
      ) {
        issues.push(label + ' broken or private link ' + link);
      } else if (anchor && target.endsWith('.md')) {
        const ids = [...readFileSync(target, 'utf8').matchAll(/^#+ (.*)$/gm)].map((m) =>
          m[1]
            .toLowerCase()
            .replace(/[^a-z0-9 -]/g, '')
            .replaceAll(' ', '-'),
        );
        if (!ids.includes(anchor)) issues.push(label + ' missing heading ' + link);
      }
    }
    if (!label.startsWith('docs/work/') || basename(file) === 'README.md') continue;
    try {
      const metadata = JSON.parse(content.split('---')[1]);
      const { id, status, delivery, depends_on } = metadata;
      if (items.has(id) || basename(file) !== id + '.md' || !/^GRAPH-\d+$/.test(id))
        issues.push(label + ' inconsistent ID');
      if (
        !['idea', 'planned', 'active', 'blocked', 'validated', 'done', 'dropped'].includes(status) ||
        !['none', 'worktree', 'integrated', 'released'].includes(delivery) ||
        !Array.isArray(depends_on)
      )
        issues.push(label + ' invalid metadata');
      if (['validated', 'done'].includes(status) && /^- \[ \]/m.test(content))
        issues.push(label + ' has open acceptance criteria');
      items.set(id, metadata);
    } catch {
      issues.push(label + ' invalid work record');
    }
  }
  const visited = new Set(),
    visiting = new Set();
  function visit(id) {
    if (visiting.has(id)) {
      issues.push(id + ' dependency cycle');
      return;
    }
    if (visited.has(id)) return;
    const row = items.get(id);
    if (!row) {
      issues.push('missing item ' + id);
      return;
    }
    visiting.add(id);
    const deps = Array.isArray(row.depends_on) ? row.depends_on : [];
    for (const dep of [row.parent, ...deps].filter(Boolean)) {
      visit(dep);
      if (
        deps.includes(dep) &&
        ['validated', 'done'].includes(row.status) &&
        !['validated', 'done'].includes(items.get(dep)?.status)
      )
        issues.push(id + ' has incomplete dependency ' + dep);
    }
    if (
      row.parent &&
      items.get(row.parent)?.status === 'done' &&
      !['validated', 'done', 'dropped'].includes(row.status)
    )
      issues.push(id + ' has closed parent');
    visiting.delete(id);
    visited.add(id);
  }
  for (const id of items.keys()) visit(id);
  return issues;
}
if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const issues = check(resolve(import.meta.dirname, '..'));
  if (issues.length) {
    console.error(issues.join('\n'));
    process.exitCode = 1;
  } else console.log('Local links, work item IDs, states and relationships passed.');
}

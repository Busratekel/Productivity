import fs from 'fs';
import path from 'path';

const repoRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
const files = [
  'Frontend/productivity-webapp/src/components/AdminPanel.tsx',
  'Frontend/productivity-webapp/src/components/WorkerInterface.tsx',
  'Frontend/productivity-webapp/src/components/AdminLogin.tsx',
];

for (const rel of files) {
  const file = path.join(repoRoot, rel);
  let content = fs.readFileSync(file, 'utf8');

  content = content.replace(
    /fetch\('\$\{API_BASE_URL\}([^']*)',\s*\{/g,
    'fetch(`${API_BASE_URL}$1`, {'
  );

  // fetch(apiUrl(`...`, { opts }) -> fetch(apiUrl(`...`), { opts })
  content = content.replace(
    /fetch\(apiUrl\(`([^`]+)`,\s*(\{)/g,
    'fetch(apiUrl(`$1`), $2'
  );

  // fetch(apiUrl(`...`); missing paren before semicolon
  content = content.replace(
    /fetch\(apiUrl\(`([^`]+)`\);/g,
    'fetch(apiUrl(`$1`));'
  );

  fs.writeFileSync(file, content, 'utf8');
  console.log('Fixed', rel);
}

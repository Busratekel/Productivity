import fs from 'fs';
import path from 'path';

const repoRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
const root = path.join(repoRoot, 'Frontend/productivity-webapp/src');
const files = [
  'components/AdminPanel.tsx',
  'components/WorkerInterface.tsx',
  'components/AdminLogin.tsx',
  'services/api.ts',
  'services/socket.ts',
];

for (const rel of files) {
  const file = path.join(root, rel);
  let content = fs.readFileSync(file, 'utf8');

  content = content.replace(
    /fetch\('http:\/\/localhost:7001\/api([^']*)'\)/g,
    "fetch(apiUrl('/api$1'))"
  );
  content = content.replace(
    /fetch\(`http:\/\/localhost:7001\/api/g,
    'fetch(apiUrl(`'
  );
  content = content.replace(/http:\/\/localhost:7001\/api/g, '${API_BASE_URL}');
  content = content.replace(
    /const API_BASE_URL = '\$\{API_BASE_URL\}';/g,
    ''
  );
  content = content.replace(
    /const API_BASE_URL = 'http:\/\/localhost:7001\/api';/g,
    ''
  );
  content = content.replace(
    /private readonly API_URL = '\$\{API_BASE_URL\}';/g,
    ''
  );
  content = content.replace(
    /private readonly API_URL = 'http:\/\/localhost:7001';/g,
    ''
  );

  if (!content.includes("from '../config/apiBase'") && !content.includes('from "../config/apiBase"')) {
    const importLine =
      rel.startsWith('services/')
        ? "import { API_BASE_URL, API_ORIGIN, apiUrl } from '../config/apiBase';\n"
        : "import { API_BASE_URL, apiUrl } from '../config/apiBase';\n";

    const lines = content.split('\n');
    let insertAt = 0;
    for (let i = 0; i < lines.length; i++) {
      if (lines[i].startsWith('import ')) insertAt = i + 1;
      else if (insertAt > 0) break;
    }
    lines.splice(insertAt, 0, importLine.trimEnd());
    content = lines.join('\n');
  }

  if (rel === 'services/socket.ts' && !content.includes('this.API_URL')) {
    content = content.replace(
      'class SocketService {',
      'class SocketService {\n  private readonly API_URL = API_ORIGIN || window.location.origin;'
    );
  }

  fs.writeFileSync(file, content, 'utf8');
  console.log('Updated', rel);
}

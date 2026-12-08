import json
import pathlib
import re
import subprocess

root = pathlib.Path('C:/Users/Yzn/Desktop/project/PengiunL-PL')
out = pathlib.Path('C:/Users/Yzn/AppData/Local/hermes/cache/scratch/penguin-library-followups')
patterns = {
    'credential_assignment': re.compile(r'''(?i)(?:api_key|apiKey|secret|password|token|passwd)\s*=\s*['"][^'"]{6,}['"]'''),
    'shell_or_eval': re.compile(r'\bos\.system\s*\(|\beval\s*\(|\bexec\s*\(|\bshell\s*=\s*True'),
    'unsafe_deserialization': re.compile(r'pickle\.loads?\s*\(|BinaryFormatter|NetDataContractSerializer|TypeNameHandling\.All'),
}
findings = []
tracked = subprocess.run(['git', 'diff', '--name-only', '-z'], cwd=root, capture_output=True, check=True).stdout.decode('utf-8').split('\0')
untracked = subprocess.run(['git', 'ls-files', '--others', '--exclude-standard', '-z'], cwd=root, capture_output=True, check=True).stdout.decode('utf-8').split('\0')
paths = sorted({name for name in tracked + untracked if name.startswith(('src/', 'tests/')) and pathlib.Path(name).suffix in {'.cs', '.ts', '.tsx'}})
for name in paths:
    if name in untracked:
        lines = list(enumerate((root / name).read_text(encoding='utf-8-sig').splitlines(), 1))
    else:
        diff = subprocess.run(['git', 'diff', '--unified=0', '--', name], cwd=root, capture_output=True, text=True, encoding='utf-8', check=True).stdout
        number = 0
        lines = []
        for line in diff.splitlines():
            if line.startswith('@@'):
                number = int(re.search(r'\+(\d+)', line).group(1))
            elif line.startswith('+') and not line.startswith('+++'):
                lines.append((number, line[1:]))
                number += 1
            elif line.startswith(' '):
                number += 1
    for number, text in lines:
        for kind, pattern in patterns.items():
            if not pattern.search(text):
                continue
            synthetic = name.startswith('tests/') or '/tests/' in name
            public_constant = kind == 'credential_assignment' and name.endswith('/EpicLibraryClient.cs') and 'ClientSecret' in text
            findings.append({'path': name, 'line': number, 'pattern': kind,
                             'classification': 'synthetic-test-fixture' if synthetic else 'published-protocol-client-constant' if public_constant else 'requires-review'})
result = {'scope': 'Added lines of modified source; complete untracked source/test files. Values intentionally omitted.',
          'scanned_source_files': len(paths), 'findings': findings,
          'unresolved': [row for row in findings if row['classification'] == 'requires-review']}
(out / 'static-security-scan.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
print(json.dumps(result, indent=2))
if result['unresolved']:
    raise SystemExit(1)

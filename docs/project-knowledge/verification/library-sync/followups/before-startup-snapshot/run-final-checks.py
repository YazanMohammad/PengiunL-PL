import collections
import datetime
import json
import os
import pathlib
import re
import subprocess
import time

root = pathlib.Path('C:/Users/Yzn/Desktop/project/PengiunL-PL')
out = pathlib.Path('C:/Users/Yzn/AppData/Local/hermes/cache/scratch/penguin-library-followups')
env = dict(os.environ, TEMP=str(out.parent), TMP=str(out.parent))
checks = [
    ('backend-build-verified.log', ['dotnet', 'build', 'PenguinLauncher.sln', '-c', 'Release', '--no-restore', '--verbosity', 'minimal']),
    ('format-verified.log', ['dotnet', 'format', 'PenguinLauncher.sln', '--no-restore', '--verify-no-changes', '--verbosity', 'minimal']),
    ('format-library-verified.log', ['dotnet', 'format', 'PenguinLauncher.sln', '--no-restore', '--verify-no-changes', '--include', 'src/PenguinLauncher/Services/LibrarySync/LibraryStore.cs', 'src/PenguinLauncher/Services/Storage/JsonStorageService.cs', 'tests/PenguinLauncher.Tests/LibrarySync/LibraryTransactionTests.cs', 'src/PenguinLauncher/Services/LibrarySync/LibrarySyncService.cs', 'tests/PenguinLauncher.Tests/LibrarySync/LibraryLifecycleTests.cs', 'tests/PenguinLauncher.Tests/LibrarySync/LibrarySyncServiceTests.cs', 'src/PenguinLauncher/Endpoints/LibraryEndpoints.cs', '--verbosity', 'minimal']),
    ('diff-verified.log', ['git', 'diff', '--check']),
    ('nuget-audit-verified.json', ['dotnet', 'list', 'PenguinLauncher.sln', 'package', '--vulnerable', '--include-transitive', '--format', 'json']),
]
records = []
for name, command in checks:
    started = datetime.datetime.now(datetime.timezone.utc).isoformat()
    before = time.monotonic()
    process = subprocess.run(command, cwd=root, env=env, capture_output=True)
    (out / name).write_bytes(process.stdout + process.stderr)
    records.append({'command': command, 'cwd': str(root), 'started_at_utc': started, 'duration_seconds': round(time.monotonic() - before, 3), 'exit_code': process.returncode, 'log': name})
    print(name, 'exit', process.returncode)
    text = (process.stdout + process.stderr).decode('utf-8-sig', errors='replace')
    if name == 'format-verified.log':
        counts = collections.Counter(pathlib.PureWindowsPath(path).name for path in re.findall(r'^(.+?\.cs)\(\d+,\d+\): error', text, re.M))
        print('Formatter diagnostics:', json.dumps(dict(counts)), 'total:', sum(counts.values()))
    else:
        print(text[-4000:])
(out / 'verified-checks.json').write_text(json.dumps(records, indent=2), encoding='utf-8')
if any(row['exit_code'] for row in records if row['log'] != 'format-verified.log'):
    raise SystemExit('A non-baseline gate failed; inspect logs before claiming success.')

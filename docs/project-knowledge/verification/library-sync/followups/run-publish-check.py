import datetime
import json
import os
import pathlib
import subprocess
import time

root = pathlib.Path('C:/Users/Yzn/Desktop/project/PengiunL-PL')
work = pathlib.Path('C:/Users/Yzn/AppData/Local/hermes/cache/scratch/penguin-library-followups')
output = work / 'publish-win-x64'
command = ['dotnet', 'publish', 'src/PenguinLauncher/PenguinLauncher.csproj', '-c', 'Release', '--no-restore', '--output', str(output), '--verbosity', 'minimal']
started = datetime.datetime.now(datetime.timezone.utc).isoformat()
before = time.monotonic()
process = subprocess.run(command, cwd=root, env=dict(os.environ, TEMP=str(work.parent), TMP=str(work.parent)), capture_output=True)
(work / 'publish-verified.log').write_bytes(process.stdout + process.stderr)
record = {'command': command, 'cwd': str(root), 'started_at_utc': started, 'duration_seconds': round(time.monotonic() - before, 3), 'exit_code': process.returncode, 'log': 'publish-verified.log', 'output_directory': str(output)}
(work / 'publish-verification.json').write_text(json.dumps(record, indent=2), encoding='utf-8')
print(json.dumps(record, indent=2))
print((process.stdout + process.stderr).decode('utf-8-sig', errors='replace')[-5000:])
raise SystemExit(process.returncode)

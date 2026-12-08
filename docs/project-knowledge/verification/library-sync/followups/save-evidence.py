import collections
import datetime
import hashlib
import json
import pathlib
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET

root = pathlib.Path('C:/Users/Yzn/Desktop/project/PengiunL-PL')
work = pathlib.Path('C:/Users/Yzn/AppData/Local/hermes/cache/scratch/penguin-library-followups')
destination = root / 'docs/project-knowledge/verification/library-sync/followups'
destination.mkdir(parents=True, exist_ok=True)
namespace = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}

def trx_counts(path):
    document = ET.parse(path).getroot()
    return {key: int(value) for key, value in document.find('t:ResultSummary/t:Counters', namespace).attrib.items()}

backend = trx_counts(work / 'backend-verified.trx')
assert backend['failed'] == 0 and backend['passed'] == backend['total'] and backend['notExecuted'] == 0
ansi = re.compile(r'\x1b\[[0-?]*[ -/]*[@-~]')
ui_text = ansi.sub('', (work / 'frontend-verified.log').read_text(encoding='utf-8-sig'))
ui_match = re.search(r'Tests\s+(\d+) passed\s+\((\d+)\)', ui_text)
ui_files = re.search(r'Test Files\s+(\d+) passed\s+\((\d+)\)', ui_text)
assert ui_match and ui_match.group(1) == ui_match.group(2)
assert ui_files and ui_files.group(1) == ui_files.group(2)
review = json.loads((work / 'review-read-consistency-final.json').read_text(encoding='utf-8-sig'))
assert type(review.get('passed')) is bool
for key in ['security_concerns', 'logic_errors', 'suggestions']:
    assert isinstance(review.get(key), list)
assert not review['passed'] or not (review['security_concerns'] or review['logic_errors'])
review_sources = json.loads((work / 'review-source-manifest.json').read_text(encoding='utf-8-sig'))
for entry in review_sources:
    assert hashlib.sha256((root / entry['path']).read_bytes()).hexdigest() == entry['sha256'], 'Source changed after review input: ' + entry['path']

headers = {}
for name in ['review.log', 'review-second.log', 'review-final.log', 'review-projection.log', 'review-verified.log', 'review-transaction.log', 'review-transaction-final.log', 'review-startup-final.log', 'review-read-consistency-final.log']:
    header = '\n'.join((work / name).read_text(encoding='utf-8-sig', errors='replace').splitlines()[:11]) + '\n'
    assert 'provider: openai' in header and 'model: gpt-6.1-sol' in header
    headers[name] = header
    (destination / (pathlib.Path(name).stem + '-provider.txt')).write_text(header, encoding='utf-8')

checks = json.loads((work / 'verified-checks.json').read_text(encoding='utf-8-sig'))
assert all(row['exit_code'] == 0 for row in checks if row['log'] != 'format-verified.log')
publish = json.loads((work / 'publish-verification.json').read_text(encoding='utf-8-sig'))
assert publish['exit_code'] == 0
published_directory = pathlib.Path(publish['output_directory'])
published_executable = published_directory / 'PenguinLauncher.exe'
assert published_executable.is_file(), 'Publish did not produce the application executable'
published_app = {'path': str(published_executable), 'bytes': published_executable.stat().st_size, 'sha256': hashlib.sha256(published_executable.read_bytes()).hexdigest()}
format_text = (work / 'format-verified.log').read_text(encoding='utf-8-sig')
format_counts = dict(collections.Counter(pathlib.PureWindowsPath(path).name for path in re.findall(r'^(.+?\.cs)\(\d+,\d+\): error', format_text, re.M)))
audit = json.loads((work / 'npm-audit-current.json').read_text(encoding='utf-8-sig'))
audit_command = json.loads((work / 'npm-audit-current-command.json').read_text(encoding='utf-8-sig'))
audit_counts = audit['metadata']['vulnerabilities']
assert len(audit['vulnerabilities']) == audit_counts['total']
assert sum(value for key, value in audit_counts.items() if key != 'total') == audit_counts['total']
assert audit_command['exit_code'] == (1 if audit_counts['total'] else 0)
security_scan = json.loads((work / 'static-security-scan.json').read_text(encoding='utf-8-sig'))
assert not security_scan['unresolved']
dependency_manifest = 'src/penguinlauncher-ui/package.json'
base_manifest = json.loads(subprocess.run(['git', 'show', 'HEAD:' + dependency_manifest], cwd=root, capture_output=True, check=True).stdout)
current_manifest = json.loads((root / dependency_manifest).read_text(encoding='utf-8-sig'))
dependency_fields = ['dependencies', 'devDependencies', 'optionalDependencies', 'peerDependencies', 'overrides', 'resolutions']
lockfile = 'src/penguinlauncher-ui/package-lock.json'
base_lock = subprocess.run(['git', 'show', 'HEAD:' + lockfile], cwd=root, capture_output=True, check=True).stdout
dependencies_changed = any(base_manifest.get(field) != current_manifest.get(field) for field in dependency_fields) or json.loads(base_lock) != json.loads((root / lockfile).read_text(encoding='utf-8-sig'))

paths = set()
for command in [['git', 'diff', '--name-only', '--diff-filter=ACMR', '-z'], ['git', 'ls-files', '--others', '--exclude-standard', '-z']]:
    names = subprocess.run(command, cwd=root, capture_output=True, check=True).stdout.decode('utf-8').split('\0')
    paths.update(name for name in names if name.startswith(('src/', 'tests/')) and pathlib.Path(name).suffix in {'.cs', '.ts', '.tsx', '.html'} and (root / name).is_file())
sources = []
for name in sorted(paths):
    data = (root / name).read_bytes()
    sources.append({'path': name, 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()})

html = (root / 'src/PenguinLauncher/wwwroot/index.html').read_text(encoding='utf-8-sig')
references = re.findall(r'(?:src|href)="(/assets/[^"<>]+)"', html)
assert references, 'Built entrypoint has no local assets'
built_assets = []
for reference in ['/index.html'] + references:
    source = root / 'src/PenguinLauncher/wwwroot' / reference.lstrip('/')
    data = source.read_bytes()
    release = published_directory / 'wwwroot' / reference.lstrip('/')
    built_assets.append({'path': source.relative_to(root).as_posix(), 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest(), 'release_output_matches': release.is_file() and release.read_bytes() == data})
assert all(asset['release_output_matches'] for asset in built_assets), 'Published web output is stale'

# Keep execution output and verdicts, not copies of full source/authorization constants in reviewer prompts.
for path in work.iterdir():
    if not path.is_file() or path.name.startswith('review-input') or path.name.endswith('-input.md'):
        continue
    if path.name in headers:
        continue
    if path.suffix in {'.trx', '.json', '.log', '.py'}:
        shutil.copy2(path, destination / path.name)
regressions = [{'file': path.name, 'counts': trx_counts(path)} for path in sorted(work.glob('*.trx'))]
report = {
    'verified_at_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
    'base_commit': subprocess.run(['git', 'rev-parse', 'HEAD'], cwd=root, capture_output=True, text=True, check=True).stdout.strip(),
    'status': 'lifecycle-followups-implemented-review-approved' if review['passed'] else 'lifecycle-followups-implemented-review-not-approved',
    'backend_tests': backend,
    'frontend_tests_passed': int(ui_match.group(1)),
    'frontend_test_files_passed': int(ui_files.group(1)),
    'verification_commands': [
        {'command': ['dotnet', 'test', 'PenguinLauncher.sln', '--no-restore'], 'exit_code': 0, 'log': 'backend-verified.log', 'results': 'backend-verified.trx'},
        {'command': ['npm', 'test'], 'cwd': 'src/penguinlauncher-ui', 'exit_code': 0, 'log': 'frontend-verified.log'},
        {'command': ['npm', 'run', 'typecheck'], 'cwd': 'src/penguinlauncher-ui', 'exit_code': 0, 'log': 'typecheck-verified.log'},
        {'command': ['npm', 'run', 'build'], 'cwd': 'src/penguinlauncher-ui', 'exit_code': 0, 'log': 'frontend-build-verified.log'},
    ] + checks + [publish],
    'independent_review': review,
    'reviewed_source_manifest': review_sources,
    'review_limit': 'Independent text-only OpenAI Codex review, not live vendor/security certification.',
    'remaining': review['security_concerns'] + review['logic_errors'],
    'whole_repository_formatter': {'exit_code': next(row['exit_code'] for row in checks if row['log'] == 'format-verified.log'), 'diagnostics_by_file': format_counts, 'total_diagnostics': sum(format_counts.values())},
    'npm_audit': {'status': 'current-query-reported-findings' if audit_counts['total'] else 'current-query-clean', 'command': audit_command, 'counts': audit_counts, 'response_file': 'npm-audit-current.json', 'dependencies_changed': dependencies_changed, 'earlier_network_timeouts': 'Retained in npm-audit-final.json and npm-audit-retry.json; fresh query now completed.'},
    'static_security_scan': security_scan,
    'source_scope': 'Modified/untracked source and tests relative to base; includes work predating this continuation. Earlier verification snapshots are preserved in the parent directory.',
    'sources': sources,
    'built_assets': built_assets,
    'published_application': published_app,
    'published_output_directory': str(published_directory),
    'regression_executions': regressions,
    'not_tested': ['live vendor accounts or launcher sessions', 'native Photino or external-link behavior', 'real game launch/install/logout/switch', 'cross-process serialization', 'every external edit of ordinary state.json'],
}
(destination / 'summary.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
print(json.dumps({'evidence_directory': str(destination), 'backend_passed': backend['passed'], 'frontend_passed': int(ui_match.group(1)), 'source_hashes': len(sources), 'review_source_hashes_verified': len(review_sources), 'review_passed': review['passed'], 'formatter_diagnostics': sum(format_counts.values()), 'published_assets_match': all(asset['release_output_matches'] for asset in built_assets), 'published_executable': published_app}, indent=2))

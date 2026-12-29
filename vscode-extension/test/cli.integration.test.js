'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const test = require('node:test');
const { CisCli, cliEnvironment } = require('../lib/cis-cli');
const { EventEmitter } = require('node:events');
const { gettingStartedModel } = require('../lib/getting-started');
const { runRepositoryImport } = require('../lib/repository-import');

test('child environments preserve native PATH spelling, platform case and parent variables', () => {
  const parent = Object.freeze({ Path: 'Ω;;mixed;Ω', Dotnet_Add_Global_Tools_To_Path: 'true' });
  assert.deepEqual(cliEnvironment('cis.exe', parent, true), { Path: parent.Path, DOTNET_ADD_GLOBAL_TOOLS_TO_PATH: '0' });
  assert.equal(cliEnvironment('cis', parent, false).Dotnet_Add_Global_Tools_To_Path, 'true');
  assert.throws(() => cliEnvironment('cis.exe', { ...parent, PATH: 'alias' }, true), /once/);
  const input = { PATH: 'x'.repeat(8192) };
  assert.equal(cliEnvironment('cis.exe', input, true).PATH, input.PATH);
  assert.throws(() => cliEnvironment('cmd.exe', input, true), /limit/);
  assert.throws(() => cliEnvironment('cis.exe', { PATH: 'x'.repeat(32767) }, true), /limit/);
});

test('version, query, failed command and cancelled foreground launches receive private environments', async () => {
  const root = os.tmpdir();
  const executable = path.join(root, 'CIS with spaces', process.platform === 'win32' ? 'cis.exe' : 'cis');
  const before = { ...process.env };
  const seen = [];
  let cancel;
  const vscode = { workspace: { isTrusted: true, getConfiguration: () => ({ get: () => executable }) },
    ProgressLocation: { Notification: 1 }, window: { withProgress: (_, action) =>
      action({ report() {} }, { onCancellationRequested(fn) { cancel = fn; return { dispose() {} }; } }) } };
  function inspect(file, options) {
    assert.equal(file, executable);
    assert.equal(options.shell, false);
    assert.equal(options.env.DOTNET_ADD_GLOBAL_TOOLS_TO_PATH, '0');
    assert.notEqual(options.env, process.env);
    assert.ok(!seen.includes(options.env));
    seen.push(options.env);
  }
  const processes = {
    execFile(file, args, options, done) {
      inspect(file, options);
      queueMicrotask(() => args.includes('failed') ? done(Object.assign(new Error('failed'), { code: 4 }), '', 'failed')
        : done(null, args.includes('--version') ? '0.3.0' : '{}', ''));
      return { stderr: new EventEmitter() };
    },
    spawn(file, args, options) {
      inspect(file, options);
      const child = new EventEmitter();
      child.stdout = new EventEmitter();
      child.stderr = new EventEmitter();
      child.kill = () => queueMicrotask(() => child.emit('close', 1));
      queueMicrotask(() => cancel());
      return child;
    },
  };
  const cli = new CisCli(vscode, { appendLine() {}, append() {} }, { root: () => root }, processes);
  await cli.version();
  await cli.query(['host', 'environment'], { repository: false });
  await assert.rejects(cli.query(['failed']), /failed/);
  await assert.rejects(cli.runForeground('Check', ['host', 'environment'], { cancellable: true, details: false }), /cancelled/);
  assert.equal(seen.length, 4);
  assert.deepEqual({ ...process.env }, before);
});

const repository = path.resolve(__dirname, '..', '..');
const executableName = process.platform === 'win32' ? 'cis.exe' : 'cis';
const executable = [
  path.join(repository, 'src', 'Cis.Host', 'bin', 'Release', 'net10.0', executableName),
  path.join(repository, 'src', 'Cis.Host', 'bin', 'Debug', 'net10.0', executableName),
].find(candidate => fs.existsSync(candidate));

// Trace: TC-VSC-001-001, TC-VSC-018-001, TC-VSC-020-001.
test('packaged CLI contract supports version and agent-provider discovery', { skip: executable ? false : 'Build Cis.Host before the integration test.' }, async () => {
  const vscode = {
    workspace: {
      isTrusted: true,
      getConfiguration: () => ({ get: (key, fallback) => key === 'executablePath' ? executable : fallback }),
    },
  };
  const authority = { root: () => repository, needsSelection: () => false };
  const output = { appendLine() {} };
  const cli = new CisCli(vscode, output, authority);

  const version = await cli.version();
  const providers = await cli.query(['agent', 'providers']);

  assert.equal(version.compatible, true);
  assert.equal(providers.exitCode, 0);
  assert.ok(providers.providers.some(provider => provider.id === 'codex'));
  assert.ok(providers.providers.some(provider => provider.id === 'claude'));
  assert.ok(providers.providers.every(provider => Array.isArray(provider.modes) && Array.isArray(provider.permissions)));
});

test('Getting Started authority initialization follows the CLI dry-run and confirmed workspace contract', { skip: executable ? false : 'Build Cis.Host first.' }, async () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cis-start-cli-'));
  try {
    const vscode = { workspace: { workspaceFolders: [{ name: 'docs' }], isTrusted: true,
      getConfiguration: () => ({ get: (key, fallback) => key === 'executablePath' ? executable : fallback }) } };
    const authority = { root: () => root, needsSelection: () => false };
    const cli = new CisCli(vscode, { appendLine() {} }, authority);
    const args = ['workspace', 'init', '--repo', root, '--root', 'docs/cis',
      '--ecosystem', 'banking', '--ecosystem-name', 'Banking', '--product', 'deposits', '--product-name', 'Term Deposits'];
    const plan = await cli.query([...args, '--dry-run'], { repository: false });
    assert.equal(plan.applied, false);
    assert.deepEqual(plan.errors, []);
    assert.ok(plan.repositoryInitialization.filesToCreate.length > 0);
    assert.equal(fs.existsSync(path.join(root, '.cis', 'workspace.yml')), false);
    const result = await cli.query([...args, '--yes'], { repository: false });
    assert.equal(result.applied, true);
    const ready = gettingStartedModel(vscode, authority);
    assert.equal(ready.configured, true);
    assert.equal(ready.product, 'Term Deposits');
    assert.equal(ready.next.action, 'wizard');
  } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

test('existing repository import accepts product ownership and identity without applying the dry run', { skip: executable ? false : 'Build Cis.Host first.' }, async () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cis-import-cli-'));
  try {
    const vscode = { workspace: { isTrusted: true,
      getConfiguration: () => ({ get: (key, fallback) => key === 'executablePath' ? executable : fallback }) } };
    const authority = { root: () => root, needsSelection: () => false };
    const cli = new CisCli(vscode, { appendLine() {} }, authority);
    const plan = await cli.query(['repo', 'import', '--workspace', root, '--source', root,
      '--root', 'docs/cis', '--participation', 'owned', '--relationship', 'none',
      '--ecosystem', 'parr', '--product', 'parr', '--ecosystem-name', 'PARR', '--product-name', 'PARR',
      '--dry-run'], { repository: false });
    assert.equal(plan.status, 'dry-run');
    assert.equal(plan.applied, false);
    assert.deepEqual(plan.errors, []);
    assert.deepEqual(plan.collisions, []);
    assert.equal(plan.repositories.length, 1);
    assert.equal(plan.repositories[0].participation, 'owned');
    assert.equal(plan.repositories[0].relationship, 'none');
    assert.ok(plan.repositories[0].filesToCreate.length > 0);
    assert.equal(fs.existsSync(path.join(root, '.cis', 'workspace.yml')), false);
    assert.equal(fs.existsSync(path.join(root, 'docs', 'cis')), false);
  } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

test('CLI import saves reviewed edits from the UI handoff and retains them on repeat', { skip: executable ? false : 'Build Cis.Host first.' }, async () => {
  // Exercise a noncanonical Windows spelling; the handoff must use the preview identity.
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cis-import-merge-cli-')).replaceAll('\\', '/');
  const original = '# Existing instructions\n\nKeep the project workflow.\n';
  fs.writeFileSync(path.join(root, 'AGENTS.md'), original);
  try {
    const vscode = { workspace: { isTrusted: true,
      getConfiguration: () => ({ get: (key, fallback) => key === 'executablePath' ? executable : fallback }) } };
    const cli = new CisCli(vscode, { appendLine() {} }, { root: () => root, needsSelection: () => false });
    const args = ['repo', 'import', '--workspace', root, '--source', root, '--root', 'docs/cis',
      '--participation', 'owned', '--relationship', 'none', '--ecosystem', 'parr', '--product', 'parr'];
    const plan = await cli.query([...args, '--dry-run'], { repository: false });
    assert.equal(plan.status, 'dry-run');
    assert.equal(plan.fileMerges[0].currentContent, original);
    assert.match(plan.mergeReviewHash, /^sha256:[a-f0-9]{64}$/u);
    assert.equal(fs.readFileSync(path.join(root, 'AGENTS.md'), 'utf8'), original);
    const edited = plan.fileMerges[0].proposedContent.replace('Keep the project workflow.\n', '')
      .replace('## Human-readable content\n', '') + '\n+ A real Markdown bullet\n';
    const result = await runRepositoryImport({ runForeground: (_title, command, options) => cli.query(command, options) }, {
      args: [...args, '--merge-review', plan.mergeReviewHash, '--yes'],
      fileMerges: [{ repositoryPath: plan.fileMerges[0].repositoryPath, relativePath: 'AGENTS.md', content: edited }],
    });
    assert.equal(result.applied, true);
    assert.equal(fs.readFileSync(path.join(root, 'AGENTS.md'), 'utf8'), edited);
    const repeated = await cli.query([...args, '--yes'], { repository: false });
    assert.equal(repeated.status, 'unchanged');
    assert.equal(fs.readFileSync(path.join(root, 'AGENTS.md'), 'utf8'), edited);
    assert.equal(gettingStartedModel(vscode, { root: () => root, needsSelection: () => false }).configured, true);
  } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

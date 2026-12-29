// Exercise the adapter extracted from the VSIX in Node and in a clean VS Code host.
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');

async function check(extension, repo, vscode) {
  const { CisCli } = require(path.join(extension, 'lib', 'cis-cli.js'));
  const cli = new CisCli(vscode, { appendLine() {}, append() {} }, { root: () => repo });
  const original = process.env.PATH;
  const executable = cli.executable();
  assert.ok(path.isAbsolute(executable));
  const version = await cli.version();
  assert.equal(version.raw.split('+', 1)[0], require(path.join(extension, 'package.json')).version);
  const responses = await Promise.all(Array.from({ length: 4 }, () =>
    cli.query(['host', 'environment'], { repository: false, cache: false })));
  assert.ok(responses.every(result => result.policy === 'child-environment-v1'));
  await assert.rejects(cli.query(['host', 'missing-probe'], { repository: false }));
  assert.ok(process.env.PATH === original);
  assert.ok(cli.executable() === executable);
}

if (require.main === module) {
  const [, , folder, executable, repo] = process.argv;
  check(folder, repo, { workspace: { isTrusted: true, getConfiguration: () => ({ get: () => executable }) } })
    .catch(error => { console.error('Packaged VSIX adapter checks failed.', error.kind || error.name); process.exitCode = 1; });
}

exports.run = async function run() {
  const vscode = require('vscode');
  const extension = vscode.extensions.getExtension('andrewspiteri.change-impact-studio');
  assert.ok(extension);
  await extension.activate();
  const repo = vscode.workspace.workspaceFolders[0].uri.fsPath;
  const receipt = path.join(repo, 'editor-check.ok');
  if (!vscode.workspace.isTrusted) {
    const { CisCli } = require(path.join(extension.extensionPath, 'lib', 'cis-cli.js'));
    const original = process.env.PATH;
    const cli = new CisCli(vscode, { appendLine() {}, append() {} }, { root: () => repo });
    await assert.rejects(cli.version(), { kind: 'untrusted-workspace' });
    assert.throws(() => cli.query(['host', 'environment']), { kind: 'untrusted-workspace' });
    assert.ok(process.env.PATH === original);
    fs.writeFileSync(receipt, 'restricted');
    return;
  }
  await check(extension.extensionPath, repo, vscode);
  fs.writeFileSync(receipt, 'passed');
};

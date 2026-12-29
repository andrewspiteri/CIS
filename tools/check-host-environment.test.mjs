import { strict as assert } from 'node:assert';
import { test } from 'node:test';
import { violation } from './check-host-environment.mjs';

test('rejects direct, delegated and generated environment writers', () => {
  for (const source of [
    'Environment.SetEnvironmentVariable("OTHER", value,\n EnvironmentVariableTarget.User);',
    '[Environment]::SetEnvironmentVariable("x", $value, "Machine")',
    'Registry.SetValue(key, name, value);',
    'using var hive = win.OpenSubKey(name, writable: true);',
    'key.DeleteValue(variable);',
    'key.SetValue(variable, replacement);',
    'RegSetValueExW(h, variable, 0, REG_SZ, value, length);',
    'reg.exe add HKCU\\Environment /v Path /d something',
    'echo "export PATH=x" >> /etc/environment',
    'var script = "setx.exe PATH something";',
    'Set-ItemProperty HKCU:\\Environment -Name Path -Value something',
    'echo "export PATH=x" >> ~/.bashrc',
    'Add-Content -Path $PROFILE -Value "x"',
    'process.env.PATH = newValue;',
    'echo folder >> "$GITHUB_PATH"',
  ]) assert.ok(violation(source));
  assert.equal(violation('start.Environment["PATH"] = path;'), undefined);
  assert.equal(violation('Registry.CurrentUser.OpenSubKey("Environment", writable: false);'), undefined);
  assert.equal(violation('// Never use setx PATH value'), undefined);
});

// Defense in depth. Runtime checks on disposable workers cover SDK side effects.
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { resolve } from 'node:path';

const rules = [
  ['persistent .NET environment', /\bSetEnvironmentVariable\s*\([^;]{0,800}?(?:EnvironmentVariableTarget\s*[\].:]+\s*(?:User|Machine)|,\s*['"](?:User|Machine)['"]\s*\))/iu],
  ['writable registry key', /(?:\.|::)(?:CreateSubKey|DeleteSubKey(?:Tree)?|DeleteValue|SetValue)\s*\(|\.OpenSubKey\s*\([^;]{0,400}?,\s*(?:writable\s*:\s*)?\$?true\b/iu],
  ['durable registry writer', /\b(?:Registry(?:Key)?\s*[.:]+\s*SetValue|RegSetValue(?:Ex)?[AW]?|reg(?:\.exe)?\s+(?:add|delete)\b|Set-ItemProperty|New-ItemProperty|Remove-ItemProperty)\b/iu],
  ['persistent command', /\bsetx(?:\.exe)?\s+(?:\/[ms]\s+|["'$%a-z_])/iu],
  ['host environment key', /(?:HKCU|HKLM|HKEY_CURRENT_USER|HKEY_LOCAL_MACHINE)[^;\n]{0,130}\\+Environment\b[^;\n]{0,120}(?:\.SetValue|\.DeleteValue|\s+\/v\b)/iu],
  ['profile write', /(?:>>?|tee\b|(?:set|add)-content\b|out-file\b|writeFile(?:Sync)?\s*\()[^\n;]{0,150}(?:[\\/"'~]\.(?:bashrc|zshrc|bash_profile|profile)\b|\/etc\/(?:environment|profile)|\$profile\b)/iu],
  ['shared PATH', /(?:\bprocess\.env\.path\s*=(?!=)|\$env:path\s*\+?=(?!=)|\bSetEnvironmentVariable\s*\(\s*["']path["']|>>[^\n]{0,40}GITHUB_PATH)/iu],
];

export function violation(source) {
  // Retain generated code inside strings. Report only file and rule, never the source.
  const text = source.replace(/^\s*(?:\/\/|#)[^\n]*/gmu, '');
  return rules.find(([, pattern]) => pattern.test(text))?.[0];
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const files = execFileSync('git', ['ls-files', '-co', '--exclude-standard', '-z', '--',
    'src', 'tools', 'examples', 'vscode-extension', '.github/workflows'], { encoding: 'utf8' }).split('\0')
    .filter(file => /\.(?:cs|psm?1|psd1|sh|m?js|cjs|ts|cmd|bat|yml|yaml|props|targets|csproj|py)$/iu.test(file)
      && !file.startsWith('vscode-extension/test/') && !file.endsWith('.test.mjs')
      && file !== 'tools/check-host-environment.mjs');
  if (files.length === 0) throw new Error('No executable sources found for host isolation checks.');
  for (const file of files) {
    const issue = violation(readFileSync(file, 'utf8'));
    if (issue) {
      console.error(file + ' violates host isolation (' + issue + '). Review the launch boundary.');
      process.exitCode = 1;
    }
  }
  console.log('Host isolation sources checked:', files.length);
}

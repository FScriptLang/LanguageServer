import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {mkdtempSync, readFileSync, rmSync, writeFileSync} from 'node:fs';
import path from 'node:path';
import {tmpdir} from 'node:os';
import {test} from 'node:test';
import {publishRelease} from './publish-release.mjs';

function fixture(t) {
  const root = mkdtempSync(path.join(tmpdir(), 'lsp-publish-test-'));
  t.after(() => rmSync(root, {recursive: true, force: true}));
  const previous = process.cwd();
  process.chdir(root);
  t.after(() => process.chdir(previous));
  const notes = '- Independent server release.\n\n**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/base...v1.0.0\n';
  writeFileSync('CHANGELOG.md', `# Changelog\n\n## [Unreleased]\n\n## [1.0]\n\n### [v1.0.0]\n\n${notes}`);
  const bytes = Buffer.from('verified archive');
  const manifest = {schemaVersion: 2, repository: 'FScriptLang/LanguageServer', version: '1.0.0',
    fscriptVersion: '0.96.1', revision: 'a'.repeat(40), runtime: '11.0',
    archive: {name: 'fscript-lsp-1.0.0-dotnet.zip', sha256: createHash('sha256').update(bytes).digest('hex')}};
  writeFileSync(manifest.archive.name, bytes);
  writeFileSync('fscript-lsp-1.0.0.json', JSON.stringify(manifest));
  return {root, bytes, manifest, notes};
}

test('publication verifies local assets and publishes exactly the selected tag, archive, manifest and notes', t => {
  const f = fixture(t), calls = [];
  const run = args => {
    calls.push(args);
    if (args[0] === 'api') return '[[]]';
    assert.deepEqual(args.slice(0, 4), ['release', 'create', 'v1.0.0', '--verify-tag']);
    assert.equal(readFileSync(args[args.indexOf('--notes-file') + 1], 'utf8'), f.notes);
    assert.deepEqual(args.slice(-2), [path.join(f.root, f.manifest.archive.name), path.join(f.root, 'fscript-lsp-1.0.0.json')]);
    return '';
  };
  publishRelease('v1.0.0', f.root, run);
  assert.equal(calls.length, 2);
  writeFileSync(f.manifest.archive.name, 'corrupt');
  assert.throws(() => publishRelease('v1.0.0', f.root, run), /checksum/);
  assert.equal(calls.length, 2, 'Invalid assets must never reach GitHub');
});

test('retries retain verified existing bytes and reject different provenance or altered published archives', t => {
  const f = fixture(t), calls = [];
  let existing = {...f.manifest};
  // A rebuild can have different ZIP timestamps: verify the original bytes against their manifest.
  let bytes = Buffer.from('original published archive');
  existing.archive = {...existing.archive, sha256: createHash('sha256').update(bytes).digest('hex')};
  const run = args => {
    calls.push(args);
    if (args[0] === 'api') return JSON.stringify([[{tag_name:'v1.0.0', body:f.notes, draft:false, prerelease:false}]]);
    assert.deepEqual(args.slice(0, 3), ['release', 'download', 'v1.0.0']);
    const name = args[args.indexOf('--pattern') + 1];
    const directory = args[args.indexOf('--dir') + 1];
    writeFileSync(path.join(directory, name), name.endsWith('.json') ? JSON.stringify(existing) : bytes);
    return '';
  };
  publishRelease('v1.0.0', f.root, run);
  assert.equal(calls.length, 3);
  existing.revision = 'b'.repeat(40);
  assert.throws(() => publishRelease('v1.0.0', f.root, run), /do not overwrite/);
  existing.revision = f.manifest.revision;
  bytes = Buffer.from('corrupt published archive');
  assert.throws(() => publishRelease('v1.0.0', f.root, run), /do not overwrite/);
});

test('GitHub lookup failures do not fall through to creating a release', t => {
  const f = fixture(t);
  assert.throws(() => publishRelease('v1.0.0', f.root, () => { throw new Error('GitHub unavailable'); }), /GitHub unavailable/);
});

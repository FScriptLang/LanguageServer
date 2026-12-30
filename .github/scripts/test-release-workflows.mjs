import assert from 'node:assert/strict';
import {readFileSync, mkdtempSync, mkdirSync, cpSync, rmSync, writeFileSync} from 'node:fs';
import {execFileSync} from 'node:child_process';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {load} from 'js-yaml';
import {test} from 'node:test';

const workflow = name => load(readFileSync(new URL(`../workflows/${name}.yml`, import.meta.url), 'utf8'));

test('PR builds have no publishing credentials and validate the actual staged distribution', () => {
  const ci = workflow('ci');
  assert.ok(Object.hasOwn(ci.on, 'pull_request'));
  assert.deepEqual(ci.permissions, {contents: 'read'});
  assert.doesNotMatch(JSON.stringify(ci), /secrets\.|"secrets"|"environment"|id-token|pull_request_target/);
  const steps = ci.jobs.build.steps;
  assert.equal(steps[0].with['persist-credentials'], false);
  assert.match(steps[0].with.ref, /inputs.release_tag/);
  for (const target of ['build', 'test', 'verify-distribution', 'test-release-management']) {
    assert.ok(steps.some(step => step.run?.startsWith(`make ${target}`)));
  }
  const make = readFileSync(new URL('../../Makefile', import.meta.url), 'utf8');
  assert.match(make, /--self-contained false.*UseAppHost=false/);
  assert.match(make, /FSCRIPT_RELEASE_SERVER_DIR=.*dotnet test/);
  assert.ok(make.indexOf('FSCRIPT_RELEASE_SERVER_DIR=') < make.indexOf('node .github/scripts/package-language-server.mjs'));
  const workspace = readFileSync(new URL('../../WORKSPACE', import.meta.url), 'utf8');
  assert.match(workspace, /id = "6ae115ba87040d459b6ccf40"/);
  assert.match(workspace, /terrabuild: "latest"/);
  assert.match(make, /run-terrabuild.sh build/);
  assert.match(make, /run-terrabuild.sh test --restore/);
  const serverTests = readFileSync(new URL('../../tests/FScript.LanguageServer.Tests/PROJECT', import.meta.url), 'utf8');
  assert.match(serverTests, /target test \{[^}]*depends_on = \[ target\.\^build \]/s);
  const releaseAssets = steps.find(step => step.with?.name === 'language-server-release-assets');
  assert.equal(releaseAssets.with['include-hidden-files'], true,
    'The generated archives live under the hidden .out directory');
  assert.deepEqual(releaseAssets.with.path.trim().split('\n'), ['.out/fscript-lsp-*-dotnet.zip', '.out/fscript-lsp-*.json']);
});

test('tag publication and manual retries select the immutable tag and wait for all verification', () => {
  const release = workflow('release');
  assert.deepEqual(release.on.push.tags, ['v[0-9]*.[0-9]*.[0-9]*']);
  assert.equal(release.on.workflow_dispatch.inputs.release_tag.required, true);
  assert.deepEqual(release.permissions, {contents: 'read'});
  assert.equal(release.concurrency['cancel-in-progress'], false);
  assert.equal(release.jobs.build.needs, 'validate');
  assert.equal(release.jobs.build.uses, './.github/workflows/ci.yml');
  assert.match(release.jobs.build.with.release_tag, /inputs.release_tag/);
  const mac = release.jobs['verify-macos'];
  assert.deepEqual(mac.needs, ['validate', 'build']);
  assert.equal(mac['runs-on'], 'virtualrunner-macos');
  assert.equal(mac.environment, undefined);
  assert.equal(mac.steps[0].with['persist-credentials'], false);
  assert.equal(mac.steps[1].with.name, 'language-server-release-assets');
  assert.match(mac.steps[2].run, /verify-macos.mjs.*GITHUB_SHA/);
  assert.match(release.jobs.validate.steps.at(-1).run, /GITHUB_REF.*refs\/tags\/.*RELEASE_TAG/);
  assert.deepEqual(release.jobs.publish.needs, ['validate', 'build', 'verify-macos']);
  assert.equal(release.jobs.publish.environment, 'release');
  assert.deepEqual(release.jobs.publish.permissions, {contents: 'write'});
  for (const name of ['validate', 'publish']) {
    assert.match(release.jobs[name].steps[0].with.ref, /refs\/tags\/.*inputs.release_tag/);
    assert.equal(release.jobs[name].steps[0].with['persist-credentials'], false);
  }
  const publish = release.jobs.publish.steps;
  assert.equal(publish.find(step => step.uses?.startsWith('actions/download-artifact')).with.name,
    'language-server-release-assets');
  assert.ok(publish.some(step => step.run?.includes('publish-release.mjs')));
  assert.doesNotMatch(JSON.stringify(release), /secrets\.|id-token|npm publish|nuget push|vsce|--clobber/);
});

test('release preparation previews safely, then commits only notes and creates an annotated independent tag', t => {
  const root = mkdtempSync(path.join(tmpdir(), 'fscript-lsp-release-'));
  t.after(() => rmSync(root, {recursive: true, force: true}));
  const git = (...args) => execFileSync('git', ['-C', root, ...args], {encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe']}).trim();
  git('init', '-q', '-b', 'main');
  for (const [key, value] of [['user.name', 'Release test'], ['user.email', 'test@example.invalid'],
    ['commit.gpgSign', 'false'], ['tag.gpgSign', 'false'], ['core.hooksPath', '/dev/null']]) git('config', key, value);
  git('remote', 'add', 'origin', 'https://github.com/FScriptLang/LanguageServer.git');
  mkdirSync(path.join(root, '.github'));
  cpSync(fileURLToPath(new URL('.', import.meta.url)), path.join(root, '.github/scripts'), {
    recursive: true, filter: source => !source.includes('node_modules')
  });
  writeFileSync(path.join(root, 'CHANGELOG.md'), '# Changelog\n\n## [Unreleased]\n\n- Independent server release.\n');
  git('add', '.'); git('commit', '-qm', 'Initial server');
  const before = git('rev-parse', 'HEAD');
  const script = path.join(root, '.github/scripts/release.sh');
  const run = (...args) => execFileSync('bash', [script, ...args], {cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe']});
  assert.match(run('v1.0.0', 'true'), /LanguageServer\/compare\//);
  assert.equal(git('rev-parse', 'HEAD'), before);
  assert.equal(git('tag'), '');
  writeFileSync(path.join(root, 'untracked'), 'dirty');
  assert.throws(() => run('v1.0.0'), error => /Working tree is not clean/.test(String(error.stdout) + String(error.stderr)));
  rmSync(path.join(root, 'untracked'));
  run('v1.0.0');
  assert.equal(git('cat-file', '-t', 'v1.0.0'), 'tag');
  assert.equal(git('show', '--pretty=', '--name-only', 'HEAD'), 'CHANGELOG.md');
  assert.match(readFileSync(path.join(root, 'CHANGELOG.md'), 'utf8'), /### \[v1.0.0\]/);
  assert.throws(() => run('v1.0.0'), error => /already exists/.test(String(error.stdout) + String(error.stderr)));
});

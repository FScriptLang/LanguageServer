import {createHash} from 'node:crypto';
import {execFileSync} from 'node:child_process';
import {readFileSync, mkdtempSync, rmSync, writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {parseReleaseTag} from './release-tag.mjs';

// Retry only the already-published bytes. Never replace assets on an immutable release.
export function publishRelease(tag, directory, run = (args, options = {}) =>
  execFileSync('gh', args, {encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], ...options})) {
  const {version} = parseReleaseTag(tag);
  const archiveName = `fscript-lsp-${version}-dotnet.zip`;
  const manifestName = `fscript-lsp-${version}.json`;
  const manifest = JSON.parse(readFileSync(path.join(directory, manifestName)));
  if (manifest.version !== version || manifest.repository !== 'FScriptLang/LanguageServer'
    || manifest.archive?.name !== archiveName
    || manifest.archive.sha256 !== createHash('sha256').update(readFileSync(path.join(directory, archiveName))).digest('hex')) {
    throw new Error('Release assets do not match the requested server version/checksum.');
  }
  const scratch = mkdtempSync(path.join(tmpdir(), 'fscript-lsp-publish-'));
  try {
    const notes = execFileSync('bash', [fileURLToPath(new URL('./extract-release-notes.sh', import.meta.url)), tag], {encoding: 'utf8'});
    const notesPath = path.join(scratch, 'notes.md');
    writeFileSync(notesPath, notes);
    // Listing distinguishes a missing release from network/auth failures; failed lookups abort.
    const releases = JSON.parse(run(['api', '--paginate', '--slurp', 'repos/{owner}/{repo}/releases?per_page=100'])).flat();
    const existing = releases.find(release => release.tag_name === tag);
    if (existing) {
      if (existing.draft || existing.prerelease || existing.body?.trim() !== notes.trim()) {
        throw new Error('Existing release metadata differs; do not rewrite published releases.');
      }
      for (const name of [archiveName, manifestName]) {
        run(['release', 'download', tag, '--pattern', name, '--dir', scratch]);
      }
      const published = JSON.parse(readFileSync(path.join(scratch, manifestName)));
      const {archive: candidateArchive, ...candidateMetadata} = manifest;
      const {archive: publishedArchive, ...publishedMetadata} = published;
      if (JSON.stringify(publishedMetadata) !== JSON.stringify(candidateMetadata)
        || publishedArchive?.name !== archiveName
        || publishedArchive.sha256 !== createHash('sha256').update(readFileSync(path.join(scratch, archiveName))).digest('hex')) {
        throw new Error('Published assets differ from this source/version or fail their checksum; do not overwrite them.');
      }
      // ZIP timestamps can differ on a rebuild. Keep the verified, already-published bytes.
      return;
    }
    run(['release', 'create', tag, '--verify-tag', '--title', tag, '--notes-file', notesPath,
      path.join(directory, archiveName), path.join(directory, manifestName)]);
  } finally {
    rmSync(scratch, {recursive: true, force: true});
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  publishRelease(process.argv[2], process.argv[3]);
}

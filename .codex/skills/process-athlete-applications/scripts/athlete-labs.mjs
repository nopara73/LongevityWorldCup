#!/usr/bin/env node

// Run from the solution root. Keep private input and output off the SSH command
// line, out of the public athlete tree and out of normal processing logs.
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { lstatSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../../../', import.meta.url));
const idPattern = /^[0-9a-f]{32}$/;
// On an older deployment an unknown flag would start another copy of the website.
const ssh = "sudo -n -H -u www-data sh -c 'cd /var/www/LongevityWorldCup/publish && grep -aFq LabProcessorCommand LongevityWorldCup.Website.dll && exec dotnet LongevityWorldCup.Website.dll --athlete-labs'";

function request(input) {
  const payload = JSON.stringify(input);
  if (Buffer.byteLength(payload) > 50 * 1024 * 1024) throw Error('Reviewed files must fit within 50 MB.');
  const child = spawnSync('ssh', ['-T', '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=yes',
    '-o', 'ConnectTimeout=15', 'lwc-server', ssh], {
    input: payload, maxBuffer: 128 * 1024 * 1024, timeout: 180_000, windowsHide: true
  });
  if (child.status !== 0) throw Error('Lab command failed. Check SSH access and deployed version. Verify status before retrying.');
  const answer = JSON.parse(child.stdout);
  if (answer.error) throw Error(answer.error);
  if (input.id && (answer.preview ?? answer).id !== input.id) throw Error('Lab ID mismatch.');
  return answer;
}

function folder(parent, name) {
  const dir = join(parent, name);
  try { mkdirSync(dir, { mode: 0o700 }); } catch (e) { if (e.code !== 'EEXIST') throw e; }
  if (!lstatSync(dir).isDirectory()) throw Error('Expected a private directory.');
  return dir;
}

function read(path) {
  if (!lstatSync(path).isFile()) throw Error('Expected a regular file.');
  return readFileSync(path);
}

function save(path, bytes) {
  writeFileSync(path, bytes, { flag: 'wx', mode: 0o600 });
}

function run([action, id, approval, ...extra]) {
  if (action === 'list' && id === undefined) {
    const cases = new Map();
    let after;
    for (;;) {
      const page = request({ action, after });
      if (!Array.isArray(page)) throw Error('Unexpected lab queue response.');
      for (const item of page) {
        if (!idPattern.test(item.id) || cases.has(item.id)) throw Error('Lab queue changed. Restart discovery.');
        cases.set(item.id, item);
      }
      if (page.length < 100) return [...cases.values()];
      after = page.at(-1).id;
    }
  }
  const commitReview = action === 'send-approved' || action === 'prepare-application';
  if (!idPattern.test(id) || extra.length || (!commitReview && !['status', 'fetch', 'preview', 'preview-result', 'archive'].includes(action))
      || (commitReview ? !/^[a-f0-9]{64}$/.test(approval) : approval !== undefined))
    throw Error('Use list, status ID, fetch ID, preview ID, preview-result ID, prepare-application ID DIGEST, send-approved ID DIGEST or archive ID.');
  if (action === 'status') return request({ action, id });

  const dir = folder(folder(folder(root, '.artifacts'), 'pending-lab-reviews'), id);
  if (action === 'fetch') {
    const { pages, ...details } = request({ action, id });
    const originals = folder(dir, 'originals');
    folder(dir, 'reviewed');
    for (const [i, page] of pages.entries()) {
      if (!['jpg', 'png', 'webp'].includes(page.extension)) throw Error('Unrecognized image format.');
      save(join(originals, 'proof_' + (i + 1) + '.' + page.extension), Buffer.from(page.bytes, 'base64'));
    }
    save(join(dir, 'case.json'), JSON.stringify(details, null, 2));
    return { id, pages: pages.length, applied: details.applied };
  }
  if (action === 'archive') {
    const { filename, bytes } = request({ action, id });
    if (!/^[^<>:"/\\|?*\x00-\x1f]+\.zip$/i.test(filename)) throw Error('Unsafe archive filename.');
    save(join(dir, filename), Buffer.from(bytes, 'base64'));
    return { id, saved: true };
  }

  const details = JSON.parse(read(join(dir, 'case.json')));
  const panel = JSON.parse(read(join(dir, 'panel.json')));
  if (details.id !== id || !details.drawDate || !panel.Date) throw Error('Check the case and collection date.');
  const reviewed = folder(dir, 'reviewed');
  const names = readdirSync(reviewed).sort((a, b) => a.localeCompare(b, 'en', { numeric: true }));
  if (!names.length || names.length > 37) throw Error('Choose 1 to 37 reviewed pages.');
  const proofs = names.map((name, i) => {
    const match = /^proof_(\d+)\.(png|jpg|webp)$/.exec(name);
    if (!match || Number(match[1]) !== i + 1) throw Error('Use consecutive reviewed proof_1.png, proof_2.jpg, etc.');
    return read(join(reviewed, name));
  });
  const proofPics = proofs.map((bytes, i) => 'data:image/' + names[i].split('.').at(-1).replace('jpg', 'jpeg')
    + ';base64,' + bytes.toString('base64'));
  const answer = request({ action, id, review: { panel, proofPics, proofChecked: true, submittedDrawDate: details.drawDate }, approval });
  if (!commitReview) {
    if (typeof answer.preview.resultInWelcome !== 'boolean' || answer.preview.drawDate !== panel.Date
        || answer.preview.submittedDrawDate !== details.drawDate)
      throw Error('Check the deployed review command and collection dates before approval.');
    const hashes = proofs.map(bytes => createHash('sha256').update(bytes).digest('hex'));
    if (JSON.stringify(hashes) !== JSON.stringify(answer.preview.proofHashes))
      throw Error('The server would modify the proof. Check for duplicates, metadata, size and format before approval.');
  }
  return answer;
}

try {
  console.log(JSON.stringify(run(process.argv.slice(2))));
} catch (error) {
  // Never echo a JSON parser excerpt containing private material.
  console.error(error instanceof SyntaxError ? 'Invalid or incomplete lab data.' : error.message);
  process.exitCode = 1;
}

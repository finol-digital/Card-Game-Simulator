const assert = require('node:assert/strict');
const { test } = require('node:test');
const { route, verifyCurrentPreview } = require('./preview-routing.cjs');
function fixture(eventName, prs = [], pr) {
  const outputs = {};
  return {
    outputs,
    context: { eventName, sha: 'new', repo: { owner: 'owner', repo: 'repo' }, payload: { pull_request: pr } },
    github: { rest: { pulls: { list: {}, get: async () => ({ data: prs[0] }) }, repos: { listPullRequestsAssociatedWithCommit: {} } }, paginate: async () => prs },
    core: { setOutput: (k,v) => outputs[k] = v, info() {}, setFailed: message => outputs.failure = message },
  };
}
const open = sha => ({ state: 'open', number: 1, head: { sha, repo: { full_name: 'owner/repo' } } });
test('matching open PR owns a develop push', async () => {
  const f = fixture('push', [open('new')]); await route(f);
  assert.equal(f.outputs.run, 'false');
});
test('unrelated PR does not suppress push', async () => {
  const f = fixture('push', [open('old')]); await route(f);
  assert.equal(f.outputs.run, 'true');
});
test('PR events own validation and previews', async () => {
  for (const action of ['opened', 'synchronize', 'reopened']) {
    const f = fixture('pull_request', [], open('new')); f.context.payload.action = action;
    await route(f); assert.deepEqual(f.outputs, { run: 'true', isPr: 'true' });
  }
});
test('release is never routed into previews', async () => {
  const f = fixture('release', [open('new')]); await route(f);
  assert.deepEqual(f.outputs, { run: 'true', isPr: 'false' });
});
test('manual mode preserves associated PR detection', async () => {
  const f = fixture('workflow_dispatch', [open('new')]); await route(f);
  assert.equal(f.outputs.isPr, 'true');
});
test('current PR passes, stale or closed PR fails', async () => {
  for (const current of [open('new'), open('old'), { ...open('new'), state: 'closed' }]) {
    const f = fixture('pull_request', [current], open('new'));
    await verifyCurrentPreview(f);
    assert.equal(Boolean(f.outputs.failure), current.head.sha !== 'new' || current.state !== 'open');
  }
});
test('manual previews must still identify a current open PR', async () => {
  for (const prs of [[open('new')], [open('old')], [], [{ ...open('new'), state: 'closed' }]]) {
    const f = fixture('workflow_dispatch', prs);
    await verifyCurrentPreview(f);
    assert.equal(Boolean(f.outputs.failure), prs.length === 0 || prs[0].head.sha !== 'new' || prs[0].state !== 'open');
  }
});
test('foreign head cannot submit a trusted preview', async () => {
  const foreign = open('new'); foreign.head.repo.full_name = 'foreign/repo';
  const f = fixture('pull_request', [foreign], open('new'));
  await verifyCurrentPreview(f);
  assert.ok(f.outputs.failure);
});

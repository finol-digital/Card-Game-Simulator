// Event routing is deliberately independent of build/version calculation.
async function route({ github, context, core }) {
  const pr = context.payload.pull_request;
  let isPr = pr?.state === 'open';
  let run = true;
  if (context.eventName === 'push') {
    const prs = await github.paginate(github.rest.pulls.list, {
      ...context.repo, state: 'open', base: 'main',
      head: `${context.repo.owner}:develop`, per_page: 100,
    });
    // The matching PR's opened/synchronize/reopened event owns this revision.
    // Do not suppress a push based only on an unrelated open PR.
    run = !prs.some(p => p.head.sha === context.sha &&
      p.head.repo?.full_name === `${context.repo.owner}/${context.repo.repo}`);
  } else if (!pr && context.eventName !== 'release') {
    const prs = await github.paginate(github.rest.repos.listPullRequestsAssociatedWithCommit, {
      ...context.repo, commit_sha: context.sha, per_page: 100,
    });
    isPr = prs.some(p => p.state === 'open');
  }
  core.setOutput('run', String(run));
  core.setOutput('isPr', String(Boolean(isPr)));
  core.info(run ? 'This event owns validation.' : 'The matching PR event owns validation; skipping duplicate push work.');
}

async function verifyCurrentPreview({ github, context, core }) {
  const original = context.payload.pull_request;
  const expectedSha = original?.head.sha || context.sha;
  let numbers;
  if (original) {
    numbers = [original.number];
  } else {
    // A manual run can also have been selected as a preview during preparation.
    const associated = await github.paginate(github.rest.repos.listPullRequestsAssociatedWithCommit, {
      ...context.repo, commit_sha: context.sha, per_page: 100,
    });
    numbers = associated.filter(p => p.state === 'open').map(p => p.number);
  }
  for (const pull_number of numbers) {
    const { data: current } = await github.rest.pulls.get({ ...context.repo, pull_number });
    if (current.state === 'open' && current.head.sha === expectedSha &&
        current.head.repo?.full_name === `${context.repo.owner}/${context.repo.repo}`) return;
  }
  core.setFailed('Refusing to submit an obsolete, foreign, or closed PR preview.');
}

module.exports = { route, verifyCurrentPreview };

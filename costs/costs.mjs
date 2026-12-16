export function resolveProject(identity, projects) {
  const project = projects.get(identity.oid);
  if (!project || identity.scp) throw new Error('Unrecognized workload');
  return project;
}

// The provider reports daily UTC buckets, including days with no usage.
export async function readMonth(project, month, key, now, request = fetch) {
  if (!/^20\d\d-(0[1-9]|1[012])$/.test(month)) throw new RangeError('Invalid month');
  const date = new Date(month + '-01T00:00:00Z');
  const start = date.getTime() / 1000;
  const end = Math.floor(Math.min(now, date.setUTCMonth(date.getUTCMonth() + 1)) / 1000);
  if (start >= end) throw new RangeError('Future month');
  const url = new URL('https://api.openai.com/v1/organization/costs');
  url.search = new URLSearchParams({
    project_ids: project, group_by: 'project_id', start_time: start, end_time: end, limit: 31,
  });
  const signal = AbortSignal.timeout(9000);
  let total = 0;
  const pages = new Set();
  while (pages.size < 31) {
    const response = await request(url, {
      headers: { Authorization: 'Bearer ' + key }, redirect: 'error', signal,
    });
    if (!response.ok) throw new Error('Costs unavailable');
    const { data, has_more, next_page } = await response.json();
    if (!Array.isArray(data) || typeof has_more !== 'boolean') throw new Error('Invalid report');
    for (const day of data) {
      if (!Array.isArray(day.results)) throw new Error('Invalid bucket');
      for (const { project_id, amount } of day.results) {
        if (project_id !== project || amount?.currency !== 'usd' || !Number.isFinite(amount.value))
          throw new Error('Unexpected cost');
        total += amount.value;
      }
    }
    if (!has_more) return Number(total.toFixed(12));
    if (!next_page || typeof next_page !== 'string' || pages.has(next_page))
      throw new Error('Incomplete report');
    pages.add(next_page);
    url.searchParams.set('page', next_page);
  }
  throw new Error('Too many pages');
}

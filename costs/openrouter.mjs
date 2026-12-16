// Workspace filters use UUIDs. Analytics may enrich the dimension with the workspace label.
export async function readCredits(workspace, month, key, now, request = fetch) {
  if (!/^20\d\d-(0[1-9]|1[012])$/.test(month)) throw new RangeError('Invalid month');
  const start = new Date(month + '-01T00:00:00Z');
  const end = new Date(Math.min(now, Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + 1)));
  if (start >= end) throw new RangeError('Future month');
  const response = await request('https://openrouter.ai/api/v1/analytics/query', {
    method: 'POST', redirect: 'error', signal: AbortSignal.timeout(9000),
    headers: { Authorization: 'Bearer ' + key, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      metrics: ['credits_usage'], dimensions: ['workspace'], granularity: 'day',
      filters: [{ field: 'workspace', operator: 'eq', value: workspace.id }],
      time_range: { start: start.toISOString(), end: end.toISOString() }, limit: 100,
    }),
  });
  if (!response.ok) throw new Error('Analytics unavailable');
  const { data } = await response.json();
  if (!Array.isArray(data?.data) || data.metadata?.truncated !== false ||
      data.metadata.row_count !== data.data.length || data.warnings?.length)
    throw new Error('Incomplete analytics');
  const seen = new Set();
  let total = 0;
  for (const row of data.data) {
    const date = new Date(row.date__day);
    if ((row.workspace !== workspace.id && row.workspace !== workspace.name) ||
        !Number.isFinite(row.credits_usage) || row.credits_usage < 0 ||
        !Number.isFinite(date.getTime()) || date < start || date >= end ||
        date.getTime() % 86400000 !== 0 || seen.has(date.getTime()))
      throw new Error('Unexpected workspace cost');
    seen.add(date.getTime());
    total += row.credits_usage;
  }
  return Number(total.toFixed(12));
}

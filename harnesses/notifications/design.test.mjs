import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'

const read = path => readFileSync(path, 'utf8')
const matrix = new URL('../../docs/specs/2026-12-16-notificaciones-casos.md', import.meta.url)
const viewer = process.env.NOTIFICATIONS_VIEWER
const boards = Array.from({ length: 40 }, (_, n) => String(n + 1).padStart(2, '0'))

function scenarios() {
  return read(matrix).split(/\r?\n/).filter(line => line.startsWith('| AV-')).map(line => {
    const fields = line.slice(1, -1).split('|').map(value => value.trim())
    assert.equal(fields.length, 6, line)
    const [id, stage, level, path, given, expected] = fields
    assert.match(id, /^AV-\d{2}$/)
    assert.match(stage, /^C8\.[0-6]$/, id)
    assert.ok(level && given && expected, id)
    const steps = path === '—' ? [] : path.split(' → ')
    for (const step of steps) assert.ok(boards.includes(step), id + ' · ' + step)
    return { id, stage, steps }
  })
}

test('Cada caso tiene identidad propia y la matriz cubre todos los tableros y cortes', () => {
  const cases = scenarios()
  assert.equal(new Set(cases.map(c => c.id)).size, cases.length)
  assert.equal(new Set(cases.map(c => c.stage)).size, 7)
  assert.deepEqual([...new Set(cases.flatMap(c => c.steps))].sort(), boards)
})

test('El visor conserva las capturas, los destinos y cada paso en los tres anchos', {
  skip: viewer ? false : 'Falta NOTIFICATIONS_VIEWER para contrastar el visor local',
}, () => {
  const data = read(viewer).match(/const items=([\s\S]+?), groups=([\s\S]+?), order=Object\.values/)
  assert.ok(data, 'No se encontró el catálogo JSON del visor')
  const items = JSON.parse(data[1])
  const index = Object.values(JSON.parse(data[2])).flat().sort()
  assert.deepEqual(index, boards)
  assert.deepEqual(Object.keys(items).sort(), boards)
  const cases = scenarios()
  for (const width of [1440, 390, 320]) {
    for (const id of boards) {
      const key = id + ' · ' + width
      const shot = items[id].screens[width]
      assert.equal(shot.w, width, key)
      const png = Buffer.from(shot.p, 'base64')
      assert.equal(png.subarray(0, 8).toString('hex'), '89504e470d0a1a0a', key)
      assert.equal(png.readUInt32BE(16), width, key)
      assert.equal(png.readUInt32BE(20), shot.h, key)
      for (const [to, x, y, w, h] of shot.links) {
        assert.ok(boards.includes(to), key + ' → ' + to)
        assert.ok(x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= width && y + h <= shot.h, key)
      }
    }
    for (const { id, steps } of cases) {
      for (const [j, to] of steps.slice(1).entries()) {
        const from = steps[j]
        assert.ok(items[from].screens[width].links.some(([target]) => target === to),
          id + ' · ' + width + ' · ' + from + ' → ' + to)
      }
    }
  }
})

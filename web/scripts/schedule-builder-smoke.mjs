import assert from 'node:assert/strict'
import { Cron } from 'croner'
import { buildCronField, newCronRule, parseCronField, splitCron } from '../app/utils/cron-builder.ts'
import { fromCron, schedulePreview, toCron } from '../app/utils/schedule.ts'
import { validateSchedule } from '../shared/schedule-validation.ts'

const expressions = [
  '* * * * *',
  '0,30 8,17 * * 1-5',
  '5-55/10 8-18/2 * JAN-MAR/2 MON-FRI',
  '0 9 L * *',
  '0 9 LW * *',
  '0 9 1W,15W,LW * *',
  '0 9 * * MON#2,FRI#L',
  '0 9 * * 1-5/2#2',
  '0 9 * * 5-6L',
  '0 9 1 * +MON',
  '0 9 1 * MON',
  '0 9 * * 7',
  '0 9 ? JAN,JUN,DEC ?',
  '*/7 * * * *',
  '0 9 1,15,20-25/2 1-12/3 0,6',
  '30 2 * * *',
]
const reference = new Date('2026-12-20T00:00:00Z')
for (const expression of expressions) {
  const fields = splitCron(expression)
  assert.ok(fields)
  const andDays = fields[4].startsWith('+')
  if (andDays) fields[4] = fields[4].slice(1)
  const rebuiltFields = fields.map((field, index) => buildCronField(parseCronField(field, index), index))
  if (andDays) rebuiltFields[4] = '+' + rebuiltFields[4]
  const rebuilt = rebuiltFields.join(' ')
  for (const timezone of ['UTC', 'Asia/Manila', 'America/New_York']) {
    for (const date of [reference, new Date('2027-03-10T00:00:00Z')]) {
      assert.deepEqual(new Cron(rebuilt, { timezone }).nextRuns(30, date), new Cron(expression, { timezone }).nextRuns(30, date), `${expression} in ${timezone}`)
    }
  }
}

assert.equal(buildCronField([{ ...newCronRule(0, 'range'), start: 50, end: 10 }], 0), '')
assert.equal(buildCronField([{ ...newCronRule(0, 'step'), step: 0 }], 0), '')
assert.equal(buildCronField([{ ...newCronRule(0, 'step'), step: 61 }], 0), '')
assert.equal(buildCronField([{ ...newCronRule(2, 'values'), values: [] }], 2), '')
assert.equal(buildCronField([{ ...newCronRule(0, 'custom'), raw: '0 9' }], 0), '')
assert.equal(fromCron('0 9 L * *'), null)
assert.equal(toCron(fromCron('0 9 * * 1-5')), '0 9 * * 1,2,3,4,5')
assert.ok(schedulePreview('0 0 * * *', 'Invalid/Timezone').error)
assert.ok(schedulePreview('99 * * * *', 'UTC').error)
const invalid = ['', '0 0 * *', '0 0 0 * * *', '60 * * * *', '0 24 * * *', '0 0 0 * *', '0 0 * 13 *', '0 0 * * 8', '*/0 * * * *', '*/61 * * * *', '0 0 * * MON#6', '0 0 32W * *', '0 0 L-2 * *', '0 0 * * 5-1', '0 0 31 2 *', '0 0 31 4 *', '0 0 31 2 +MON', '1,,2 * * * *']
for (const expression of invalid) {
  const expected = validateSchedule(expression, 'Asia/Manila', reference)
  assert.ok(expected.error, expression)
  assert.equal(schedulePreview(expression, 'Asia/Manila', reference).error, expected.error)
}
for (const expression of ['0 0 29 2 *', '0 0 31 2 MON', '0 0 * * MON#5', '0 0 L,LW * *']) assert.equal(validateSchedule(expression, 'UTC', reference).error, '')
assert.ok(validateSchedule('0 0 * * *', '', reference).error)
assert.ok(validateSchedule(null, 'UTC', reference).error)
console.log(`PASS: ${expressions.length} expressions preserve their next 30 occurrences across three timezones; invalid fields rejected.`)
console.log(`PASS: ${invalid.length} invalid expressions produce matching validation errors; leap day and OR calendar rules remain valid.`)

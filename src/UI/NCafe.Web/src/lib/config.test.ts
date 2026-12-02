import { expect, test } from 'vitest'
import { parseConfig } from './config'

test('parses all three addresses and strips trailing slashes', () => {
  expect(parseConfig({
    adminBaseAddress: 'http://a/',
    cashierBaseAddress: 'http://b///',
    baristaBaseAddress: 'http://c',
  })).toEqual({
    adminBaseAddress: 'http://a',
    cashierBaseAddress: 'http://b',
    baristaBaseAddress: 'http://c',
  })
})

test('throws naming the missing key', () => {
  expect(() => parseConfig({
    adminBaseAddress: 'http://a',
    baristaBaseAddress: 'http://c',
  })).toThrow('cashierBaseAddress')
})

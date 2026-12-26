import { describe, expect, test } from 'bun:test'
import { formatRows, isLossless } from '../../../src/clients/Coral.Web/src/lib/audioFormat'

type Format = Parameters<typeof formatRows>[0]
const format = (f: Partial<Format>): Format => ({ codec: null, bitDepth: null, sampleRate: 0, bitrate: 0, channels: null, ...f })
const row = (label: string, f: Partial<Format>) => formatRows(format(f)).find(([l]) => l === label)?.[1]

describe('formatRows', () => {
  test('every value, in order', () => {
    expect(formatRows({ codec: 'flac', bitDepth: 24, sampleRate: 96000, bitrate: 2873, channels: 2 })).toEqual([
      ['Format', 'FLAC · Lossless'], ['Bitrate', '2,873 kbps'], ['Sample rate', '96kHz'], ['Bit depth', '24-bit'], ['Channels', 'Stereo'],
    ])
  })

  test('unknown values have no row', () => {
    expect(formatRows(format({}))).toEqual([])
    expect(formatRows(format({ codec: 'mp3', bitrate: 320 }))).toEqual([['Format', 'MP3 · Lossy'], ['Bitrate', '320 kbps']])
    expect(formatRows({ sampleRate: 44100, bitrate: 0 })).toEqual([['Sample rate', '44.1kHz']])
  })

  test.each([
    ['flac', 'FLAC · Lossless'], ['alac', 'ALAC · Lossless'], ['pcm', 'PCM · Lossless'], ['wavpack', 'WavPack · Lossless'],
    ['ape', 'APE · Lossless'], ['dsd', 'DSD · Lossless'], ['wmalossless', 'WMA · Lossless'], ['mp3', 'MP3 · Lossy'], ['aac', 'AAC · Lossy'],
    ['opus', 'Opus · Lossy'], ['vorbis', 'Vorbis · Lossy'], ['wma', 'WMA · Lossy'], ['FLAC', 'FLAC · Lossless'],
  ])('%s is %s', (codec, text) => expect(row('Format', { codec })).toBe(text))

  // Exact to the hertz: 22.05 is never 22.1.
  test.each([
    [8000, '8kHz'], [11025, '11.025kHz'], [22050, '22.05kHz'], [32000, '32kHz'], [44100, '44.1kHz'], [48000, '48kHz'],
    [88200, '88.2kHz'], [96000, '96kHz'], [176400, '176.4kHz'], [192000, '192kHz'], [44056, '44.056kHz'], [2822400, '2,822.4kHz'],
  ])('%i Hz is %s', (sampleRate, text) => expect(row('Sample rate', { sampleRate })).toBe(text))

  test.each([[1, 'Mono'], [2, 'Stereo'], [6, '6']])('%i channels: %s', (channels, text) => expect(row('Channels', { channels })).toBe(text))
})

test('no codec is not lossless', () => {
  expect([isLossless(null), isLossless(undefined), isLossless('')]).toEqual([false, false, false])
})

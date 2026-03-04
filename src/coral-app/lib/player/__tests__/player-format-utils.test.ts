import { formatTime, getArtistNames } from '../player-format-utils';
import type { SimpleTrackDto } from '@/lib/client/schemas';

describe('formatTime', () => {
  it('formats zero seconds', () => {
    expect(formatTime(0)).toBe('0:00');
  });

  it('formats seconds under a minute', () => {
    expect(formatTime(59)).toBe('0:59');
  });

  it('formats 90 seconds as 1:30', () => {
    expect(formatTime(90)).toBe('1:30');
  });

  it('formats over an hour with hours:mm:ss', () => {
    expect(formatTime(3661)).toBe('1:01:01');
  });
});

function makeTrack(artists: { name: string; role: string }[]): SimpleTrackDto {
  return {
    id: 'test-id',
    title: 'Test Track',
    durationInSeconds: 180,
    trackNumber: 1,
    discNumber: 1,
    album: { id: 'album-id', name: 'Test Album', albumArtistName: 'Artist' } as SimpleTrackDto['album'],
    artists: artists as SimpleTrackDto['artists'],
    favorited: false,
  };
}

describe('getArtistNames', () => {
  it('returns main artist name', () => {
    const track = makeTrack([
      { name: 'A', role: 'Main' },
      { name: 'B', role: 'Featured' },
    ]);
    expect(getArtistNames(track)).toBe('A');
  });

  it('returns "Unknown Artist" for empty artists array', () => {
    const track = makeTrack([]);
    expect(getArtistNames(track)).toBe('Unknown Artist');
  });

  it('returns "Unknown Artist" when all artists are non-Main', () => {
    const track = makeTrack([{ name: 'B', role: 'Featured' }]);
    expect(getArtistNames(track)).toBe('Unknown Artist');
  });

  it('joins multiple main artists with comma', () => {
    const track = makeTrack([
      { name: 'A', role: 'Main' },
      { name: 'C', role: 'Main' },
    ]);
    expect(getArtistNames(track)).toBe('A, C');
  });
});

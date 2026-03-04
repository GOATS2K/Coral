import { renderHook, act } from '@testing-library/react-native';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React from 'react';
import { useToggleFavoriteTrack } from '../use-toggle-favorite-track';
import type { SimpleTrackDto } from '@/lib/client/schemas';

const mockMutateAsync = jest.fn().mockResolvedValue({});
const mockRemoveMutateAsync = jest.fn().mockResolvedValue({});

jest.mock('@/lib/client/components', () => ({
  useFavoriteTrack: () => ({ mutateAsync: mockMutateAsync }),
  useRemoveFavoriteTrack: () => ({ mutateAsync: mockRemoveMutateAsync }),
}));

const mockShowToast = jest.fn();
jest.mock('@/lib/hooks/use-toast', () => ({
  useToast: () => ({ showToast: mockShowToast, toast: null, hideToast: jest.fn() }),
}));

function makeTrack(favorited: boolean): SimpleTrackDto {
  return {
    id: 'track-123',
    title: 'Test Track',
    durationInSeconds: 200,
    trackNumber: 1,
    discNumber: 1,
    album: { id: 'album-id', name: 'Album', albumArtistName: 'Artist' } as SimpleTrackDto['album'],
    artists: [{ id: 'a1', name: 'Artist', role: 'Main' }] as SimpleTrackDto['artists'],
    favorited,
  };
}

function wrapper({ children }: { children: React.ReactNode }) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return React.createElement(QueryClientProvider, { client: queryClient }, children);
}

beforeEach(() => {
  jest.clearAllMocks();
});

describe('useToggleFavoriteTrack', () => {
  it('calls favoriteTrack mutation when track is not favorited', async () => {
    const { result } = renderHook(() => useToggleFavoriteTrack(), { wrapper });
    await act(async () => {
      await result.current.toggleFavorite(makeTrack(false));
    });
    expect(mockMutateAsync).toHaveBeenCalledWith({ pathParams: { trackId: 'track-123' } });
    expect(mockRemoveMutateAsync).not.toHaveBeenCalled();
  });

  it('calls removeFavoriteTrack mutation when track is favorited', async () => {
    const { result } = renderHook(() => useToggleFavoriteTrack(), { wrapper });
    await act(async () => {
      await result.current.toggleFavorite(makeTrack(true));
    });
    expect(mockRemoveMutateAsync).toHaveBeenCalledWith({ pathParams: { trackId: 'track-123' } });
    expect(mockMutateAsync).not.toHaveBeenCalled();
  });

  it('shows toast when favoriting (showToast=true default)', async () => {
    const { result } = renderHook(() => useToggleFavoriteTrack({ showToast: true }), { wrapper });
    await act(async () => {
      await result.current.toggleFavorite(makeTrack(false));
    });
    expect(mockShowToast).toHaveBeenCalledWith('Liked "Test Track"');
  });

  it('shows toast when removing favorite', async () => {
    const { result } = renderHook(() => useToggleFavoriteTrack({ showToast: true }), { wrapper });
    await act(async () => {
      await result.current.toggleFavorite(makeTrack(true));
    });
    expect(mockShowToast).toHaveBeenCalledWith('Removed "Test Track" from favorites');
  });

  it('suppresses toast when showToast=false', async () => {
    const { result } = renderHook(() => useToggleFavoriteTrack({ showToast: false }), { wrapper });
    await act(async () => {
      await result.current.toggleFavorite(makeTrack(false));
    });
    expect(mockShowToast).not.toHaveBeenCalled();
  });
});

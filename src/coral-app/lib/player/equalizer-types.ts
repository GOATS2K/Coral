// Standard 10-band EQ frequencies
export const EQ_FREQUENCIES = [32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000] as const;

export type EQFrequency = (typeof EQ_FREQUENCIES)[number];

// Q values for each band - designed for musical overlap
// Lower frequencies need tighter Q to avoid muddiness
// Higher frequencies can have wider Q for smoother response
export const EQ_Q_VALUES: Record<EQFrequency, number> = {
  32: 1.0,
  64: 1.0,
  125: 1.0,
  250: 1.2,
  500: 1.2,
  1000: 1.4,
  2000: 1.4,
  4000: 1.6,
  8000: 1.6,
  16000: 0.7, // Wider Q at extreme high end for gentle air adjustment
};

// Band labels for UI display
export const EQ_BAND_LABELS: Record<EQFrequency, string> = {
  32: '32',
  64: '64',
  125: '125',
  250: '250',
  500: '500',
  1000: '1K',
  2000: '2K',
  4000: '4K',
  8000: '8K',
  16000: '16K',
};

export interface EQSettings {
  enabled: boolean;
  bands: Record<EQFrequency, number>; // Gain in dB (-12 to +12)
  activePreset: string | null;
}

export interface EQPreset {
  name: string;
  gains: Record<EQFrequency, number>;
}

// Built-in presets
export const EQ_PRESETS: EQPreset[] = [
  {
    name: 'Flat',
    gains: { 32: 0, 64: 0, 125: 0, 250: 0, 500: 0, 1000: 0, 2000: 0, 4000: 0, 8000: 0, 16000: 0 },
  },
  {
    name: 'Rock',
    gains: { 32: 5, 64: 4, 125: 2, 250: 0, 500: -1, 1000: 1, 2000: 3, 4000: 4, 8000: 4, 16000: 3 },
  },
  {
    name: 'Pop',
    gains: { 32: -1, 64: 1, 125: 3, 250: 4, 500: 3, 1000: 0, 2000: -1, 4000: 1, 8000: 2, 16000: 3 },
  },
  {
    name: 'Jazz',
    gains: { 32: 3, 64: 2, 125: 1, 250: 2, 500: -2, 1000: -2, 2000: 0, 4000: 1, 8000: 2, 16000: 3 },
  },
  {
    name: 'Classical',
    gains: { 32: 4, 64: 3, 125: 2, 250: 1, 500: -1, 1000: 0, 2000: 0, 4000: 2, 8000: 3, 16000: 3 },
  },
  {
    name: 'Bass Boost',
    gains: { 32: 6, 64: 5, 125: 4, 250: 2, 500: 0, 1000: 0, 2000: 0, 4000: 0, 8000: 0, 16000: 0 },
  },
  {
    name: 'Treble Boost',
    gains: { 32: 0, 64: 0, 125: 0, 250: 0, 500: 0, 1000: 1, 2000: 2, 4000: 4, 8000: 5, 16000: 5 },
  },
  {
    name: 'Vocal',
    gains: { 32: -2, 64: -1, 125: 0, 250: 2, 500: 4, 1000: 4, 2000: 3, 4000: 1, 8000: 0, 16000: -1 },
  },
  {
    name: 'Electronic',
    gains: { 32: 5, 64: 4, 125: 1, 250: 0, 500: -2, 1000: 2, 2000: 1, 4000: 3, 8000: 4, 16000: 4 },
  },
  {
    name: 'Acoustic',
    gains: { 32: 3, 64: 2, 125: 1, 250: 1, 500: 2, 1000: 1, 2000: 2, 4000: 3, 8000: 2, 16000: 2 },
  },
];

export const DEFAULT_EQ_BANDS: Record<EQFrequency, number> = {
  32: 0,
  64: 0,
  125: 0,
  250: 0,
  500: 0,
  1000: 0,
  2000: 0,
  4000: 0,
  8000: 0,
  16000: 0,
};

export const DEFAULT_EQ_SETTINGS: EQSettings = {
  enabled: true,
  bands: DEFAULT_EQ_BANDS,
  activePreset: 'Flat',
};

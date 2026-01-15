import { useState } from 'react';
import { View } from 'react-native';
import { Text } from '@/components/ui/text';
import { EQ_BAND_LABELS, EQFrequency } from '@/lib/player/equalizer-types';

interface EQBandSliderProps {
  frequency: EQFrequency;
  gain: number;
  onChange: (frequency: EQFrequency, gain: number) => void;
  disabled?: boolean;
}

export function EQBandSlider({ frequency, gain, onChange, disabled = false }: EQBandSliderProps) {
  const [isDragging, setIsDragging] = useState(false);
  const [dragGain, setDragGain] = useState(gain);

  const currentGain = isDragging ? dragGain : gain;

  const handleChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const newGain = parseFloat(e.target.value);
    setDragGain(newGain);
    onChange(frequency, newGain);
  };

  const handleDragStart = () => {
    setIsDragging(true);
    setDragGain(gain);
  };

  const handleDragEnd = () => {
    setIsDragging(false);
  };

  // Calculate fill percentage (0 dB is center at 50%)
  // For vertical slider rotated -90deg, "right" becomes "up"
  const fillPercent = ((currentGain + 12) / 24) * 100;

  // Build gradient: fill from center (50%) toward the current value
  // Since we rotate -90deg, "to right" becomes "to top"
  const gradientStyle =
    currentGain >= 0
      ? `linear-gradient(to right, hsl(var(--muted)) 0%, hsl(var(--muted)) 50%, hsl(var(--primary)) 50%, hsl(var(--primary)) ${fillPercent}%, hsl(var(--muted)) ${fillPercent}%, hsl(var(--muted)) 100%)`
      : `linear-gradient(to right, hsl(var(--muted)) 0%, hsl(var(--muted)) ${fillPercent}%, hsl(var(--primary)) ${fillPercent}%, hsl(var(--primary)) 50%, hsl(var(--muted)) 50%, hsl(var(--muted)) 100%)`;

  // Slider height in pixels - used for both container and rotated input
  const sliderHeight = 128;

  return (
    <View className="flex-col items-center" style={{ width: 48 }}>
      {/* Gain value display */}
      <Text className="text-[10px] text-muted-foreground leading-3 select-none mb-2">
        {currentGain > 0 ? '+' : ''}{currentGain.toFixed(1)}
      </Text>

      {/* Vertical slider container - rotated horizontal slider */}
      <View
        className="flex items-center justify-center"
        style={{ height: sliderHeight, width: 48 }}
      >
        <input
          type="range"
          min={-12}
          max={12}
          step={0.1}
          value={currentGain}
          onChange={handleChange}
          onMouseDown={handleDragStart}
          onMouseUp={handleDragEnd}
          onTouchStart={handleDragStart}
          onTouchEnd={handleDragEnd}
          disabled={disabled}
          className={`h-1 accent-primary cursor-pointer appearance-none rounded-full [&::-webkit-slider-thumb]:appearance-none [&::-webkit-slider-thumb]:w-3 [&::-webkit-slider-thumb]:h-3 [&::-webkit-slider-thumb]:rounded-full [&::-webkit-slider-thumb]:bg-primary [&::-moz-range-thumb]:w-3 [&::-moz-range-thumb]:h-3 [&::-moz-range-thumb]:rounded-full [&::-moz-range-thumb]:bg-primary [&::-moz-range-thumb]:border-0 ${disabled ? 'opacity-40 cursor-not-allowed' : ''}`}
          style={{
            background: gradientStyle,
            transform: 'rotate(-90deg)',
          }}
        />
      </View>

      {/* Frequency label */}
      <Text className="text-[10px] text-muted-foreground select-none mt-2">{EQ_BAND_LABELS[frequency]}</Text>
    </View>
  );
}

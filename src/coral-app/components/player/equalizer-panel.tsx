import { View, Pressable } from 'react-native';
import { useAtomValue } from 'jotai';
import { Power, RotateCcw } from 'lucide-react-native';

import { Text } from '@/components/ui/text';
import { EQBandSlider } from './eq-band-slider';
import { themeAtom } from '@/lib/state';
import { EQ_FREQUENCIES } from '@/lib/player/equalizer-types';
import { usePlayer } from '@/lib/player/use-player';

export function EqualizerPanel() {
  const { eqSettings, setEQBandGain, setEQEnabled, resetEQ } = usePlayer();
  const theme = useAtomValue(themeAtom);

  const iconColor = theme === 'dark' ? '#a1a1aa' : '#71717a';
  const activeIconColor = theme === 'dark' ? '#22c55e' : '#16a34a';

  return (
    <View className="p-4">
      {/* Header with enable toggle and reset */}
      <View className="flex-row items-center justify-between mb-4">
        <View className="flex-row items-center gap-2">
          <Pressable
            onPress={() => setEQEnabled(!eqSettings.enabled)}
            className="p-1.5 rounded-md web:hover:bg-accent/50 active:bg-accent"
          >
            <Power size={18} color={eqSettings.enabled ? activeIconColor : iconColor} />
          </Pressable>
          <Text className="font-semibold text-sm">Equalizer</Text>
        </View>

        <Pressable onPress={resetEQ} className="p-1.5 rounded-md web:hover:bg-accent/50 active:bg-accent">
          <RotateCcw size={16} color={iconColor} />
        </Pressable>
      </View>

      {/* EQ band sliders */}
      <View className="flex-row">
        {EQ_FREQUENCIES.map((freq) => (
          <EQBandSlider
            key={freq}
            frequency={freq}
            gain={eqSettings.bands[freq]}
            onChange={setEQBandGain}
            disabled={!eqSettings.enabled}
          />
        ))}
      </View>

      {/* dB scale labels */}
      <View className="flex-row justify-between mt-2">
        <Text className="text-[10px] text-muted-foreground select-none">+12</Text>
        <Text className="text-[10px] text-muted-foreground select-none">0 dB</Text>
        <Text className="text-[10px] text-muted-foreground select-none">-12</Text>
      </View>
    </View>
  );
}

import { useState } from 'react';
import { Pressable } from 'react-native';
import { SlidersHorizontal } from 'lucide-react-native';
import { useAtomValue } from 'jotai';

import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Icon } from '@/components/ui/icon';
import { EqualizerPanel } from './equalizer-panel';
import { eqSettingsAtom, themeAtom } from '@/lib/state';

export function EQButton() {
  const [open, setOpen] = useState(false);
  const eqSettings = useAtomValue(eqSettingsAtom);
  const theme = useAtomValue(themeAtom);

  const iconColor = theme === 'dark' ? '#a1a1aa' : '#71717a';
  const activeColor = eqSettings.enabled ? (theme === 'dark' ? '#22c55e' : '#16a34a') : iconColor;

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Pressable className="web:hover:opacity-70 active:opacity-50">
          <SlidersHorizontal size={20} color={activeColor} />
        </Pressable>
      </PopoverTrigger>
      <PopoverContent className="w-auto p-0 overflow-visible" align="end">
        <EqualizerPanel />
      </PopoverContent>
    </Popover>
  );
}

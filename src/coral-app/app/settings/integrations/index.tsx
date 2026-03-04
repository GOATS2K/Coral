import { ScrollView } from 'react-native';
import { Stack } from 'expo-router';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { IntegrationsSettings } from '@/components/settings/integrations-settings';

export default function IntegrationsSettingsPage() {
  const insets = useSafeAreaInsets();

  return (
    <>
      <Stack.Screen options={{ headerShown: true, title: 'Integrations', headerBackTitle: 'Settings' }} />
      <ScrollView
        className="flex-1 bg-background"
        contentContainerStyle={{ paddingBottom: insets.bottom + 16 }}
      >
        <IntegrationsSettings />
      </ScrollView>
    </>
  );
}

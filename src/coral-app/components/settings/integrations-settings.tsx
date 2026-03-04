import { View, ActivityIndicator } from 'react-native';
import { useState } from 'react';
import { useAtomValue } from 'jotai';

import { Text } from '@/components/ui/text';
import { SettingsSection } from '@/components/settings/settings-section';
import { themeAtom } from '@/lib/state';
import { useGetAvailableIntegrations, useGetLastFmConfig } from '@/lib/client/components';
import { LastFmActions } from './integrations/lastfm/lastfm-actions';
import { LastFmSetupDialog } from './integrations/lastfm/lastfm-setup-dialog';

export function IntegrationsSettings() {
  const theme = useAtomValue(themeAtom);
  const { data: availableIntegrations, isLoading: loadingAvailable } = useGetAvailableIntegrations({});
  const { data: lastFmConfig, isLoading: loadingLastFm, refetch: refetchLastFm } = useGetLastFmConfig({});

  const [showLastFmSetup, setShowLastFmSetup] = useState(false);

  if (loadingAvailable || loadingLastFm) {
    return (
      <View className="p-4 items-center">
        <ActivityIndicator />
      </View>
    );
  }

  return (
    <View className="gap-6 p-4">
      <SettingsSection>
        {availableIntegrations?.map((integration) => (
          <View
            key={integration.name}
            className="p-4 flex-row items-center border-b border-border last:border-b-0"
          >
            <View className="flex-1">
              <Text className="font-medium">{integration.displayName}</Text>
              <Text className="text-sm text-muted-foreground">{integration.description}</Text>
              {integration.name === 'LastFm' && lastFmConfig?.username && (
                <Text className="text-xs text-muted-foreground mt-1">
                  Logged in as {lastFmConfig.username}
                </Text>
              )}
            </View>
            <View className="flex-row gap-2">
              {integration.name === 'LastFm' && (
                <LastFmActions
                  config={lastFmConfig}
                  onSetup={() => setShowLastFmSetup(true)}
                  onRefetch={refetchLastFm}
                />
              )}
            </View>
          </View>
        ))}
      </SettingsSection>

      <LastFmSetupDialog
        open={showLastFmSetup}
        onOpenChange={setShowLastFmSetup}
        onSuccess={() => {
          refetchLastFm();
          setShowLastFmSetup(false);
        }}
      />
    </View>
  );
}

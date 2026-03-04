import { View, Platform, Linking } from 'react-native';
import { useMutation } from '@tanstack/react-query';

import { Text } from '@/components/ui/text';
import { Button } from '@/components/ui/button';
import { fetch as apiFetch, baseUrl } from '@/lib/client/fetcher';

interface LastFmActionsProps {
  config: { hasCredentials?: boolean; isConnected?: boolean; username?: string | null } | undefined;
  onSetup: () => void;
  onRefetch: () => void;
}

const useDisconnectLastFmSession = () =>
  useMutation({
    mutationFn: () =>
      apiFetch<void, unknown, undefined, Record<string, never>, Record<string, never>, Record<string, never>>({
        url: '/api/integrations/lastfm/session',
        method: 'DELETE',
      }),
  });

export function LastFmActions({ config, onSetup, onRefetch }: LastFmActionsProps) {
  const disconnectSession = useDisconnectLastFmSession();

  const handleConnect = () => {
    const authUrl = `${baseUrl}/api/integrations/lastfm/authorize`;

    if (Platform.OS === 'web') {
      const popup = window.open(authUrl, 'lastfm-auth', 'width=600,height=700,scrollbars=yes');

      const handleMessage = (event: MessageEvent) => {
        if (event.origin !== window.location.origin) return;
        if (event.data?.type !== 'lastfm-auth-complete') return;
        window.removeEventListener('message', handleMessage);
        if (popup && !popup.closed) popup.close();
        onRefetch();
      };

      window.addEventListener('message', handleMessage);
    } else {
      Linking.openURL(authUrl);
    }
  };

  const handleDisconnect = async () => {
    await disconnectSession.mutateAsync();
    onRefetch();
  };

  if (!config?.hasCredentials) {
    return (
      <Button variant="outline" size="sm" onPress={onSetup}>
        <Text>Setup</Text>
      </Button>
    );
  }

  if (!config.isConnected) {
    return (
      <View className="flex-row gap-2">
        <Button variant="outline" size="sm" onPress={onSetup}>
          <Text>Edit</Text>
        </Button>
        <Button size="sm" onPress={handleConnect}>
          <Text className="text-primary-foreground">Connect</Text>
        </Button>
      </View>
    );
  }

  return (
    <Button
      variant="destructive"
      size="sm"
      onPress={handleDisconnect}
      disabled={disconnectSession.isPending}
    >
      <Text className="text-white">
        {disconnectSession.isPending ? 'Disconnecting...' : 'Disconnect'}
      </Text>
    </Button>
  );
}

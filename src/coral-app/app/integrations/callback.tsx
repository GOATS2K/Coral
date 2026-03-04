import { useEffect, useState } from 'react';
import { View } from 'react-native';
import { Stack, useLocalSearchParams, useRouter } from 'expo-router';
import { CheckCircle2Icon, XCircleIcon } from 'lucide-react-native';

import { Text } from '@/components/ui/text';

export default function IntegrationCallbackPage() {
  const params = useLocalSearchParams<{ success?: string; error?: string }>();
  const router = useRouter();

  const isSuccess = params.success === 'true';
  const error = params.error;
  const [isPopup, setIsPopup] = useState(false);

  useEffect(() => {
    if (typeof window !== 'undefined' && window.opener) {
      setIsPopup(true);
      window.opener.postMessage(
        { type: 'lastfm-auth-complete', success: isSuccess },
        window.location.origin
      );
      window.close();
      return;
    }

    const timer = setTimeout(() => {
      router.replace('/settings/integrations');
    }, 2000);

    return () => clearTimeout(timer);
  }, [isSuccess, router]);

  if (isPopup) return null;

  return (
    <>
      <Stack.Screen options={{ headerShown: false }} />
      <View className="flex-1 items-center justify-center bg-background p-4">
        {isSuccess ? (
          <>
            <CheckCircle2Icon size={64} className="text-green-500 mb-4" />
            <Text variant="h3" className="mb-2">Connected!</Text>
            <Text className="text-muted-foreground text-center">
              Your integration has been set up successfully.
            </Text>
          </>
        ) : (
          <>
            <XCircleIcon size={64} className="text-destructive mb-4" />
            <Text variant="h3" className="mb-2">Connection Failed</Text>
            <Text className="text-muted-foreground text-center">
              {error === 'invalid_token' && 'The authorization link has expired. Please try again.'}
              {error === 'no_config' && 'Your integration configuration was not found.'}
              {error === 'exchange_failed' && 'Failed to complete authorization. Please try again.'}
              {!error && 'An unknown error occurred.'}
            </Text>
          </>
        )}
        <Text className="text-muted-foreground text-sm mt-8">
          Redirecting to settings...
        </Text>
      </View>
    </>
  );
}

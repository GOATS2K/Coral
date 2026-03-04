import { View, Linking } from 'react-native';
import { useState } from 'react';
import { ExternalLinkIcon } from 'lucide-react-native';

import { Text } from '@/components/ui/text';
import { Button } from '@/components/ui/button';
import { Icon } from '@/components/ui/icon';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog';
import { useSaveLastFmConfig } from '@/lib/client/components';

interface LastFmSetupDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onSuccess: () => void;
}

export function LastFmSetupDialog({ open, onOpenChange, onSuccess }: LastFmSetupDialogProps) {
  const [apiKey, setApiKey] = useState('');
  const [sharedSecret, setSharedSecret] = useState('');

  const saveConfig = useSaveLastFmConfig();

  const handleSave = async () => {
    await saveConfig.mutateAsync({
      body: { apiKey, sharedSecret },
    });
    onSuccess();
  };

  const handleOpenLastFm = () => {
    Linking.openURL('https://www.last.fm/api/account/create');
  };

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-w-md">
        <DialogHeader>
          <DialogTitle>Set up Last.fm</DialogTitle>
          <DialogDescription>
            To get started, create an API application on Last.fm, then paste your credentials below.
          </DialogDescription>
        </DialogHeader>

        <View className="gap-4 py-4">
          <Button variant="outline" onPress={handleOpenLastFm} className="flex-row gap-2">
            <Icon as={ExternalLinkIcon} className="size-4" />
            <Text>Create API Application</Text>
          </Button>

          <View className="gap-2">
            <Label>API Key</Label>
            <Input
              value={apiKey}
              onChangeText={setApiKey}
              placeholder="Enter your API key"
              autoCapitalize="none"
              autoCorrect={false}
            />
          </View>

          <View className="gap-2">
            <Label>Shared Secret</Label>
            <Input
              value={sharedSecret}
              onChangeText={setSharedSecret}
              placeholder="Enter your shared secret"
              autoCapitalize="none"
              autoCorrect={false}
              secureTextEntry
            />
          </View>
        </View>

        <DialogFooter>
          <Button variant="outline" onPress={() => onOpenChange(false)}>
            <Text>Cancel</Text>
          </Button>
          <Button
            onPress={handleSave}
            disabled={!apiKey || !sharedSecret || saveConfig.isPending}
          >
            <Text className="text-primary-foreground">
              {saveConfig.isPending ? 'Saving...' : 'Save'}
            </Text>
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

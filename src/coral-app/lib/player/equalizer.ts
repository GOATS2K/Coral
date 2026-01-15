import { EQ_FREQUENCIES, EQ_Q_VALUES, EQFrequency, EQSettings } from './equalizer-types';

export class Equalizer {
  private audioContext: AudioContext;
  private filters: Map<EQFrequency, BiquadFilterNode> = new Map();
  private preampGain: GainNode; // Pre-amplification to prevent clipping
  private inputNode: AudioNode | null = null;
  private outputNode: AudioNode | null = null;
  private enabled: boolean = true;

  constructor(audioContext: AudioContext) {
    this.audioContext = audioContext;
    this.preampGain = audioContext.createGain();
    this.preampGain.gain.value = 1; // Start at unity gain
    this.createFilters();
  }

  private createFilters(): void {
    // Create BiquadFilterNodes for each frequency band
    for (const freq of EQ_FREQUENCIES) {
      const filter = this.audioContext.createBiquadFilter();
      filter.type = 'peaking';
      filter.frequency.value = freq;
      filter.Q.value = EQ_Q_VALUES[freq];
      filter.gain.value = 0; // Start flat
      this.filters.set(freq, filter);
    }

    // Chain: preamp -> filters
    const filterArray = Array.from(this.filters.values());
    this.preampGain.connect(filterArray[0]);
    for (let i = 0; i < filterArray.length - 1; i++) {
      filterArray[i].connect(filterArray[i + 1]);
    }
  }

  /**
   * Calculate and apply preamp reduction to prevent clipping.
   * Reduces gain by the maximum boost amount across all bands.
   */
  private updatePreamp(): void {
    let maxBoost = 0;
    for (const freq of EQ_FREQUENCIES) {
      const filter = this.filters.get(freq);
      if (filter && filter.gain.value > maxBoost) {
        maxBoost = filter.gain.value;
      }
    }

    // Convert dB reduction to linear gain
    // If max boost is +12dB, reduce preamp by -12dB
    const reductionDb = -maxBoost;
    const linearGain = Math.pow(10, reductionDb / 20);

    // Apply smoothly to avoid clicks
    this.preampGain.gain.setTargetAtTime(linearGain, this.audioContext.currentTime, 0.01);
  }

  /**
   * Get the input node (preamp gain)
   */
  getInputNode(): GainNode {
    return this.preampGain;
  }

  /**
   * Get the last filter in the chain (output point)
   */
  getOutputNode(): BiquadFilterNode {
    return this.filters.get(EQ_FREQUENCIES[EQ_FREQUENCIES.length - 1])!;
  }

  /**
   * Connect the equalizer into an existing audio chain
   * @param source The source node (e.g., MediaElementAudioSourceNode)
   * @param destination The destination node (e.g., GainNode)
   */
  connect(source: AudioNode, destination: AudioNode): void {
    this.inputNode = source;
    this.outputNode = destination;

    if (this.enabled) {
      source.connect(this.getInputNode());
      this.getOutputNode().connect(destination);
    } else {
      // Bypass: connect source directly to destination
      source.connect(destination);
    }
  }

  /**
   * Disconnect the equalizer from the audio chain
   */
  disconnect(): void {
    if (this.inputNode) {
      try {
        this.inputNode.disconnect();
      } catch {
        // Already disconnected
      }
    }
    try {
      this.getOutputNode().disconnect();
    } catch {
      // Already disconnected
    }
  }

  /**
   * Set the gain for a specific frequency band
   * @param frequency The center frequency of the band
   * @param gain Gain in dB (-12 to +12)
   */
  setBandGain(frequency: EQFrequency, gain: number): void {
    const filter = this.filters.get(frequency);
    if (!filter) return;

    // Clamp gain to valid range
    const clampedGain = Math.max(-12, Math.min(12, gain));
    // Use setTargetAtTime for smooth transitions (no clicks)
    filter.gain.setTargetAtTime(clampedGain, this.audioContext.currentTime, 0.01);

    // Update preamp to prevent clipping
    // Use setTimeout to let the gain value settle before calculating
    setTimeout(() => this.updatePreamp(), 20);
  }

  /**
   * Get the current gain for a specific frequency band
   */
  getBandGain(frequency: EQFrequency): number {
    const filter = this.filters.get(frequency);
    return filter ? filter.gain.value : 0;
  }

  /**
   * Apply settings from an EQSettings object
   */
  applySettings(settings: EQSettings): void {
    this.setEnabled(settings.enabled);
    for (const freq of EQ_FREQUENCIES) {
      const filter = this.filters.get(freq);
      if (filter) {
        const clampedGain = Math.max(-12, Math.min(12, settings.bands[freq]));
        filter.gain.setTargetAtTime(clampedGain, this.audioContext.currentTime, 0.01);
      }
    }
    // Update preamp after applying all bands
    setTimeout(() => this.updatePreamp(), 20);
  }

  /**
   * Set all bands at once (useful for applying presets)
   */
  setAllBands(gains: Record<EQFrequency, number>): void {
    for (const freq of EQ_FREQUENCIES) {
      const filter = this.filters.get(freq);
      if (filter) {
        const clampedGain = Math.max(-12, Math.min(12, gains[freq]));
        filter.gain.setTargetAtTime(clampedGain, this.audioContext.currentTime, 0.01);
      }
    }
    // Update preamp after applying all bands
    setTimeout(() => this.updatePreamp(), 20);
  }

  /**
   * Enable or disable the equalizer (bypass mode)
   */
  setEnabled(enabled: boolean): void {
    if (enabled === this.enabled) return;
    if (!this.inputNode || !this.outputNode) return;

    this.enabled = enabled;

    // Reconnect the audio chain
    try {
      this.inputNode.disconnect();
    } catch {
      // Already disconnected
    }
    try {
      this.getOutputNode().disconnect();
    } catch {
      // Already disconnected
    }

    if (enabled) {
      this.inputNode.connect(this.getInputNode());
      this.getOutputNode().connect(this.outputNode);
    } else {
      // Bypass: direct connection
      this.inputNode.connect(this.outputNode);
    }
  }

  /**
   * Check if the equalizer is enabled
   */
  isEnabled(): boolean {
    return this.enabled;
  }

  /**
   * Set the input and output node references for bypass functionality.
   * Call this after manually connecting nodes to enable bypass toggle.
   * @param input The source node (e.g., MediaElementAudioSourceNode)
   * @param output The destination node (e.g., GainNode)
   */
  setBypassNodes(input: AudioNode, output: AudioNode): void {
    this.inputNode = input;
    this.outputNode = output;
  }

  /**
   * Reset all bands to flat (0 dB)
   */
  reset(): void {
    for (const freq of EQ_FREQUENCIES) {
      const filter = this.filters.get(freq);
      if (filter) {
        filter.gain.setTargetAtTime(0, this.audioContext.currentTime, 0.01);
      }
    }
    // Reset preamp to unity gain
    this.preampGain.gain.setTargetAtTime(1, this.audioContext.currentTime, 0.01);
  }

  /**
   * Get all current band gains
   */
  getAllBands(): Record<EQFrequency, number> {
    const bands: Partial<Record<EQFrequency, number>> = {};
    for (const freq of EQ_FREQUENCIES) {
      bands[freq] = this.getBandGain(freq);
    }
    return bands as Record<EQFrequency, number>;
  }
}

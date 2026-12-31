import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

extension Player {
    // MARK: Lock screen and Control Center

    /// A lock screen, Control Center, headphone or CarPlay control: the same as the in-app control, so it plays
    /// here, or goes to the other device as a hub command in remote mode.
    func lockScreen(_ command: LockScreenCommand) {
        switch command {
        case .play: setPaused(false)
        case .pause: setPaused(true)
        case .toggle: toggle()
        case .next: next()
        case .previous: previous()
        case .seek(let to): seek(to: to)
        }
    }

    func setupRemoteCommands() {
        let c = MPRemoteCommandCenter.shared()
        func add(_ command: MPRemoteCommand, _ handler: @escaping (MPRemoteCommandEvent) -> MPRemoteCommandHandlerStatus) {
            commandTargets.append(CommandTarget(command: command, token: command.addTarget(handler: handler)))
        }
        add(c.playCommand) { [weak self] _ in self?.lockScreen(.play); return .success }
        add(c.pauseCommand) { [weak self] _ in self?.lockScreen(.pause); return .success }
        add(c.togglePlayPauseCommand) { [weak self] _ in self?.lockScreen(.toggle); return .success }
        add(c.nextTrackCommand) { [weak self] _ in self?.lockScreen(.next); return .success }
        add(c.previousTrackCommand) { [weak self] _ in self?.lockScreen(.previous); return .success }
        add(c.changePlaybackPositionCommand) { [weak self] e in
            guard let e = e as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            self?.lockScreen(.seek(to: e.positionTime))
            return .success
        }
        c.skipForwardCommand.isEnabled = false
        c.skipBackwardCommand.isEnabled = false
    }

    /// What the lock screen shows now (the info without artwork). Tests read it.
    var nowPlaying: NowPlayingInfo? {
        NowPlayingInfo.make(item: current, tune: lockScreenTune, duration: duration, position: position, paused: paused, buffering: buffering,
                            waiting: waiting, device: isRemote ? mirroredDevice : nil)
    }

    /// Runs on every change to the track, pause, buffering, waiting or position (seek); writes only when what the lock
    /// screen shows changed.
    func updateNowPlaying() {
        guard !holdNowPlaying else { return }
        let center = MPNowPlayingInfoCenter.default()
        guard let now = nowPlaying else {
            guard published != Written(info: nil, image: nil) else { return }
            published = Written(info: nil, image: nil)
            center.nowPlayingInfo = nil
            center.playbackState = .stopped
            return
        }
        // The lock screen, Dynamic Island, Control Center and CarPlay always get artwork: the cover, or the
        // flat no-cover tile when there's none (or none yet, with nothing before it to keep showing).
        let img = artworkImage ?? NoCoverArt.image
        let write = Written(info: now, image: ObjectIdentifier(img))
        guard write != published else { return }
        published = write
        if artwork?.image !== img { artwork = (img, Self.artworkItem(img)) }
        var info = now.dictionary
        info[MPMediaItemPropertyArtwork] = artwork?.item
        center.nowPlayingInfo = info
        center.playbackState = paused ? .paused : .playing
        #if DEBUG
        nowPlayingWrites += 1
        #endif
        Self.log.debug("now playing: elapsed \(now.elapsed, format: .fixed(precision: 2)) rate \(now.rate) \(now.playing ? "playing" : "paused")")
    }

    /// Nonisolated: MediaPlayer calls the request handler on its own queue, and a closure made on the main actor would
    /// stop the app there (Swift 6 checks a main-actor closure's thread when it runs).
    nonisolated private static func artworkItem(_ img: UIImage) -> MPMediaItemArtwork {
        MPMediaItemArtwork(boundsSize: img.size) { _ in img }
    }

    /// While a cover loads the previous one stays up (no placeholder flash); no cover, or one that won't load,
    /// gets the no-cover tile.
    func loadArtwork(_ item: QueueItem) {
        let art = lockScreenTune == nil ? item.artwork : showing?.artwork
        guard let url = ImageStore.fullSize(art, api: app?.api, offline: app?.reachability.offline ?? false) else { artworkImage = NoCoverArt.image; return updateNowPlaying() }
        let id = item.id, tune = lockScreenTune?.id
        Task {
            let img = await ImageStore.shared.image(url)
            guard current?.id == id, lockScreenTune?.id == tune else { return }
            artworkImage = img ?? NoCoverArt.image
            updateNowPlaying()
        }
    }

    // MARK: Audio session: calls, Siri, unplugged headphones

    /// A call, Siri or another app took the session (`began`), or gave it back. While the silence holds or waits on an
    /// interruption, it is the silence's: that includes the minute after a hub drop, when this iPhone is no longer in
    /// remote mode but the silence still holds.
    func interruption(began: Bool, resume: Bool) {
        if isRemote || silence.holding || silence.interrupted {
            if began { if silence.holding { silence.interruptionBegan() } } else { silence.interruptionEnded(resume: resume) }
            return
        }
        if began { setPaused(true) } else if resume { setPaused(false) }
    }

    func observeSession() {
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] n in
            guard let raw = n.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt, let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
            let resume = (n.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt).map { AVAudioSession.InterruptionOptions(rawValue: $0).contains(.shouldResume) } ?? false
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { self?.interruption(began: type == .began, resume: resume) }
        })
        observers.append(nc.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] n in
            guard let raw = n.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
                  AVAudioSession.RouteChangeReason(rawValue: raw) == .oldDeviceUnavailable else { return }
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { if self?.isRemote == false { self?.setPaused(true) } }
        })
        // The loaded part serves only the screen. `load` turns it on when Coral is on screen.
        for (name, on) in [(UIApplication.didEnterBackgroundNotification, false), (UIApplication.willEnterForegroundNotification, true)] {
            observers.append(nc.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                // queue: .main, so this runs on the main thread.
                MainActor.assumeIsolated { self?.mpv.watchLoaded(on) }
            })
        }
    }

    /// A lock screen command's target, to remove when this player goes.
    struct CommandTarget {
        let command: MPRemoteCommand
        let token: Any
    }
}

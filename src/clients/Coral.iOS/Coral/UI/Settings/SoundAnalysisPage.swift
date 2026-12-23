import SwiftUI

/// Progress of the analysis, or "Up to date", then "Tracks at once".
struct SoundAnalysisPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var status: SoundAnalysis?
    @State private var concurrency = 1
    @State private var saving: Task<Void, Never>?
    /// For the time-left estimate: the first count seen, and when.
    @State private var start: (count: Int, at: Date)?

    var body: some View {
        SettingsPage {
            Text("Coral listens to each track once to find music that sounds alike.")
                .font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, -16)
                .fixedSize(horizontal: false, vertical: true)
            if let status {
                SoundAnalysisProgress(status: status, timeLeft: timeLeft(done: Int(status.analysedTracks), total: Int(status.totalTracks)))
                SettingsCard {
                    HStack(spacing: 8) {
                        Text("Tracks at once").font(.body)
                        Spacer(minLength: 8)
                        Text("\(concurrency)").font(.body).monospacedDigit()
                        PlusMinus(label: "Tracks analysed at once", value: $concurrency, range: 1...max(1, Int(status.cpuCores)))
                    }
                    .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
                } footer: {
                    "More is faster. It uses more of the server’s processor. The server has \(plural(Int(status.cpuCores), "core"))."
                }
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Sound analysis")
        .plainBack("Settings")
        .task {
            await Poll().run(busy: { status?.analysing == true }) {
                guard let s = try? await app.api?.run({ try await $0.getSoundAnalysis().ok.body.json }) else { return }
                if status == nil { concurrency = Int(s.maxConcurrentInstances) }
                status = s
                let done = Int(s.analysedTracks)
                if start == nil || done < (start?.count ?? 0) { start = (done, .now) }
            }
        }
        .onChange(of: concurrency) { _, n in
            guard let s = status, n != Int(s.maxConcurrentInstances) else { return }
            saving?.cancel()
            saving = Task {
                try? await Task.sleep(for: .milliseconds(400))
                guard !Task.isCancelled else { return }
                _ = try? await app.api?.run { try await $0.setSoundAnalysisConcurrency(body: .json(.init(maxConcurrentInstances: Int32(n)))) }
            }
        }
    }

    /// The app's own estimate from the rate since the page opened: "About 40 min left".
    private func timeLeft(done: Int, total: Int) -> String? {
        guard let start, done > start.count else { return nil }
        let rate = Double(done - start.count) / Date.now.timeIntervalSince(start.at)
        let s = Double(total - done) / rate
        guard s.isFinite, s > 0 else { return nil }
        if s < 90 { return "About a minute left" }
        if s < 3600 { return "About \(Int((s / 60).rounded())) min left" }
        return "About \(String(format: "%.0f", s / 3600)) h left"
    }
}

/// The progress card: "Analysing new tracks", the count, the bar and the time left; or "Up to date".
struct SoundAnalysisProgress: View {
    @Environment(Accent.self) private var accent
    let status: SoundAnalysis
    /// "About 2 h 45 min left", only once it is known.
    let timeLeft: String?

    var body: some View {
        let s = status
        let done = Int(s.analysedTracks), total = Int(s.totalTracks)
        VStack(alignment: .leading, spacing: 0) {
            if s.analysing, total > 0 {
                ViewThatFits(in: .horizontal) {
                    HStack(alignment: .firstTextBaseline) {
                        Text("Analysing new tracks").font(.headline)
                        Spacer()
                        Text("\(done.formatted()) of \(total.formatted())").font(.subheadline).monospacedDigit()
                            .foregroundStyle(Theme.accessoryDim)
                    }
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Analysing new tracks").font(.headline)
                        Text("\(done.formatted()) of \(total.formatted())").font(.subheadline).monospacedDigit()
                            .foregroundStyle(Theme.accessoryDim)
                    }
                }
                ScanBar(fraction: Double(done) / Double(total), height: 8).padding(.top, 12)
                if let left = timeLeft {
                    Text(left).font(.footnote).foregroundStyle(Theme.accessoryDim).padding(.top, 10)
                }
            } else {
                HStack(spacing: 10) {
                    Image(systemName: "checkmark").font(.system(size: 17, weight: .semibold)).foregroundStyle(accent.coral)
                        .frame(width: 20, height: 20)
                    Text("Up to date").font(.headline)
                }
                Text("New tracks are analysed after each scan.").font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, 6)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
        .accessibilityElement(children: .combine)
    }
}

struct ScanBar: View {
    @Environment(Accent.self) private var accent
    let fraction: Double
    let height: CGFloat
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(SettingsColor.tile.opacity(1.2))
                Capsule().fill(accent.coral).frame(width: g.size.width * min(1, max(0, fraction)))
            }
        }
        .frame(height: height)
    }
}

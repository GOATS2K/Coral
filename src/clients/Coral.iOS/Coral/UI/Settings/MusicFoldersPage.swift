import SwiftUI

typealias MusicFolder = Components.Schemas.MusicFolderDto
typealias SoundAnalysis = Components.Schemas.SoundAnalysisStatusDto

/// The server's folders (not links), "Checked 2 h ago" or "Scanning · 840 of 1,350" with a bar,
/// then Scan all folders now. Adding a folder needs a folder picker that isn't designed yet.
struct MusicFoldersPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var folders: [MusicFolder]?
    @State private var starting = false
    @State private var adding = false
    @State private var newPath = ""
    @State private var addError: String?

    /// #FF8A80 on dark; the darker light accent on light, for contrast on the light card.
    private var addColor: Color { scheme == .light ? accent.coral : Color(UIColor(hex: 0xFF8A80)) }

    private var scanning: Bool { folders?.contains { $0.scan.map { $0.completedAt == nil && !$0.isFailed } ?? false } ?? false }

    var body: some View {
        SettingsPage {
            if let folders {
                SettingsCard {
                    ForEach(folders, id: \.id) { f in folderRow(f, last: false) }
                    // Add folder, in the accent. The server's path is typed in (no picker yet).
                    Button { newPath = ""; adding = true } label: {
                        HStack(spacing: 8) {
                            Image(systemName: "plus").font(.system(size: 13, weight: .regular)).frame(width: 30, height: 30)
                                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(scheme == .light ? addColor.opacity(0.18) : Color(red: 1, green: 107 / 255, blue: 94 / 255).opacity(0.18)))
                            Text("Add folder").font(.body)
                            Spacer()
                        }
                        .foregroundStyle(addColor)
                        .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                } footer: { "Folders on the server with your music. Coral adds new files from them." }
                SettingsCard {
                    Button { scanAll() } label: {
                        Text("Scan all folders now").font(.body)
                            .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    .disabled(starting || scanning)
                    .opacity(starting || scanning ? 0.5 : 1)
                }
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Music folders")
        .plainBack("Settings")
        .sheet(isPresented: $adding) {
            AddFolderSheet(path: $newPath, error: addError) { await add($0) }
        }
        .task {
            await poll(every: { scanning || starting }) {
                if let f = try? await app.api?.run({ try await $0.getMusicFolders().ok.body.json }) { folders = f }
            }
        }
    }

    private func folderRow(_ f: MusicFolder, last: Bool) -> some View {
        let scan = f.scan.flatMap { $0.completedAt == nil && !$0.isFailed ? $0 : nil }
        return HStack(alignment: .top, spacing: 12) {
            Image(systemName: "folder").font(.system(size: 15, weight: .medium)).frame(width: 30, height: 30)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(SettingsColor.tile))
                .padding(.top, 17)
            VStack(alignment: .leading, spacing: 0) {
                Text(f.path).font(.body).lineLimit(1).truncationMode(.middle)
                if let scan {
                    let done = Int(scan.tracksAdded + scan.tracksUpdated)
                    let total = max(Int(scan.expectedTracks), done)
                    Text("Scanning · \(done.formatted()) of \(total.formatted())").font(.footnote).foregroundStyle(Theme.accessoryDim)
                    ScanBar(fraction: total > 0 ? Double(done) / Double(total) : 0, height: 4).padding(.top, 6)
                } else {
                    // A folder never scanned since the server started recording it reports year 1.
                    Text(f.lastScan.timeIntervalSince1970 > 0 ? "Checked \(ago(f.lastScan))" : "Never checked")
                        .font(.footnote).foregroundStyle(Theme.accessoryDim)
                }
            }
            .padding(.vertical, 12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5) } }
        }
        .padding(.leading, 16).padding(.trailing, 14)
        .frame(minHeight: 64)
        .accessibilityElement(children: .combine)
    }

    /// Adds the folder; true when the server took it (the sheet closes).
    private func add(_ path: String) async -> Bool {
        let path = path.trimmingCharacters(in: .whitespaces)
        guard !path.isEmpty else { return false }
        do {
            _ = try await app.api?.run { try await $0.addMusicFolder(body: .json(.init(path: path))).created.body.json }
            addError = nil
            newPath = ""
            folders = (try? await app.api?.run { try await $0.getMusicFolders().ok.body.json }) ?? folders
            return true
        } catch {
            addError = error.localizedDescription
            return false
        }
    }

    private func scanAll() {
        starting = true
        Task {
            _ = try? await app.api?.run { try await $0.runIndexer() }
            folders = (try? await app.api?.run { try await $0.getMusicFolders().ok.body.json }) ?? folders
            starting = false
        }
    }
}

/// "− | +" in a 32pt capsule, white .12 with a top highlight.
struct PlusMinus: View {
    let label: String
    @Binding var value: Int
    let range: ClosedRange<Int>
    var body: some View {
        HStack(spacing: 0) {
            step("minus", "Fewer", -1)
            Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.14) : .white.withAlphaComponent(0.2) }).frame(width: 1, height: 18)
            step("plus", "More", 1)
        }
        .background(Capsule().fill(SettingsColor.tile))
        .overlay(Capsule().strokeBorder(LinearGradient(colors: [.white.opacity(0.14), .clear], startPoint: .top, endPoint: .init(x: 0.5, y: 0.1)), lineWidth: 1))
        .accessibilityElement()
        .accessibilityLabel(label)
        .accessibilityValue("\(value)")
        .accessibilityAdjustableAction { d in value = min(range.upperBound, max(range.lowerBound, value + (d == .increment ? 1 : -1))) }
    }

    private func step(_ symbol: String, _ name: String, _ d: Int) -> some View {
        let ok = range.contains(value + d)
        return Button { value += d } label: {
            Image(systemName: symbol).font(.system(size: 16, weight: .medium)).frame(width: 44, height: 32).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .disabled(!ok).opacity(ok ? 1 : 0.35)
        .accessibilityLabel(name)
    }
}

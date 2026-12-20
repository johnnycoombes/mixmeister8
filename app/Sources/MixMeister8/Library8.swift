import AppKit
import AudioToolbox
import CryptoKit

// MixMeister 8 library (File › Add Files to Library…, the ⊕ button in the library, drag
// from the Finder). As in the original (manual, “Get Your Music Ready”): songs appear at
// once and are analyzed in the background —tempo, beats, measure, key—; BPM and key
// appear when each one finishes. MixMeister 8 does not write to the MixMeister library: it stores
// its own in ~/Library/Application Support/MixMeister 8/Library.json and shows them alongside those.
// Analysis runs in parallel (all cores minus two) and is cached per file: adding the
// song to a playlist does not analyze it again.

/// Disk cache of the engine analysis, per file (path, size, date) and analysis version.
enum AnalysisCache {
    /// Bump when the analysis engine changes (saved figures are no longer valid).
    static let version = "a4"
    private static let dir = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Caches/es.mixmeister8/analysis")
    private static func url(_ path: String) -> URL? {
        guard let a = try? FileManager.default.attributesOfItem(atPath: path),
              let size = a[.size] as? Int64, let mod = a[.modificationDate] as? Date else { return nil }
        var h: UInt64 = 1469598103934665603
        for b in "\(version)|\(path)|\(size)|\(mod.timeIntervalSince1970)".utf8 { h = (h ^ UInt64(b)) &* 1099511628211 }
        return dir.appendingPathComponent(String(format: "%016llx.json", h))
    }
    static func get(_ path: String) -> TrackAnalysis? {
        guard let u = url(path), let d = try? Data(contentsOf: u) else { return nil }
        return try? JSONDecoder().decode(TrackAnalysis.self, from: d)
    }
    static func put(_ path: String, _ a: TrackAnalysis) {
        guard let u = url(path), let d = try? JSONEncoder().encode(a) else { return }
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try? d.write(to: u)
    }
}

final class Library8 {
    static let shared = Library8()

    struct Entry: Codable {
        var path: String
        var fileID: String
        var title: String, artist: String, album: String, genre: String, composer: String, year: String, comments: String
        var trackNumber: Int
        var bitrate: Int
        var dateAdded: Date
        var seconds: Double?
        var bpm: Double?
        var keyTonic: Int?
        var keyMinor: Bool?
        var failed: Bool?
    }
    private struct Store: Codable { var entries: [Entry] = []; var monitored: [String] = [] }

    /// MM8_LIBRARY: another path (tests: do not touch the real library).
    private let url: URL = {
        if let p = ProcessInfo.processInfo.environment["MM8_LIBRARY"] { return URL(fileURLWithPath: p) }
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/MixMeister 8/Library.json")
    }()
    private var store = Store()
    private let queue = OperationQueue()
    private(set) var total = 0, done = 0
    private var started = Date()
    static let extensions: Set<String> = ["mp3", "m4a", "aac", "wav", "aif", "aiff", "aifc", "flac", "caf"]

    private init() {
        queue.maxConcurrentOperationCount = max(1, ProcessInfo.processInfo.activeProcessorCount - 2)
        queue.qualityOfService = .utility
        if let d = try? Data(contentsOf: url), let s = try? JSONDecoder().decode(Store.self, from: d) { store = s }
    }

    var monitored: [String] { store.monitored }
    var isBusy: Bool { done < total }

    /// At launch: MixMeister 8 songs into the library, pending analysis, and monitored folders.
    func start() {
        publish()
        for e in store.entries where e.bpm == nil && e.failed != true { enqueue(e.path) }
        if !store.monitored.isEmpty { scanMonitored(); watch() }
    }

    // MARK: Add

    /// Files or folders (walks subfolders). Returns how many new songs.
    @discardableResult
    func add(_ urls: [URL]) -> Int {
        var files: [String] = []
        let fm = FileManager.default
        for u in urls {
            var isDir: ObjCBool = false
            guard fm.fileExists(atPath: u.path, isDirectory: &isDir) else { continue }
            if isDir.boolValue, let en = fm.enumerator(at: u, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) {
                for case let f as URL in en where Self.extensions.contains(f.pathExtension.lowercased()) { files.append(f.path) }
            } else if Self.extensions.contains(u.pathExtension.lowercased()) { files.append(u.path) }
        }
        let have = Set(store.entries.map(\.path))
        let cat = Session.shared.catalog
        let new = files.filter { !have.contains($0) && !cat.hasPath($0) }
        guard !new.isEmpty else { return 0 }
        for p in new { store.entries.append(Self.entry(for: p)) }
        save(); publish()
        for p in new { enqueue(p) }
        return new.count
    }

    /// File tags (Core Audio) and a stable identifier (MD5 of the size and the start).
    private static func entry(for path: String) -> Entry {
        var info: [String: Any] = [:]
        var bitrate: UInt32 = 0
        var f: AudioFileID?
        if AudioFileOpenURL(URL(fileURLWithPath: path) as CFURL, .readPermission, 0, &f) == noErr, let f {
            var dict: Unmanaged<CFDictionary>?
            var size = UInt32(MemoryLayout<Unmanaged<CFDictionary>?>.size)
            if AudioFileGetProperty(f, kAudioFilePropertyInfoDictionary, &size, &dict) == noErr, let d = dict?.takeRetainedValue() as? [String: Any] { info = d }
            var bs = UInt32(MemoryLayout<UInt32>.size)
            AudioFileGetProperty(f, kAudioFilePropertyBitRate, &bs, &bitrate)
            AudioFileClose(f)
        }
        func s(_ k: String) -> String { (info[k] as? String) ?? "" }
        let name = ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        return Entry(path: path, fileID: fileID(path), title: s(kAFInfoDictionary_Title).isEmpty ? name : s(kAFInfoDictionary_Title),
                     artist: s(kAFInfoDictionary_Artist), album: s(kAFInfoDictionary_Album), genre: s(kAFInfoDictionary_Genre),
                     composer: s(kAFInfoDictionary_Composer), year: s(kAFInfoDictionary_Year), comments: s(kAFInfoDictionary_Comments),
                     trackNumber: Int(s(kAFInfoDictionary_TrackNumber).split(separator: "/").first ?? "") ?? 0,
                     bitrate: Int(bitrate), dateAdded: Date(), seconds: nil, bpm: nil, keyTonic: nil, keyMinor: nil, failed: nil)
    }
    static func fileID(_ path: String) -> String {
        var md5 = Insecure.MD5()
        if let h = FileHandle(forReadingAtPath: path) {
            let size = (try? h.seekToEnd()) ?? 0
            md5.update(data: withUnsafeBytes(of: size) { Data($0) })
            try? h.seek(toOffset: 0)
            if let d = try? h.read(upToCount: 65536) { md5.update(data: d) }
            try? h.close()
        } else { md5.update(data: Data(path.utf8)) }
        return md5.finalize().map { String(format: "%02X", $0) }.joined()
    }

    // MARK: Parallel analysis

    private func enqueue(_ path: String) {
        if done >= total { total = 0; done = 0; started = Date() }
        total += 1
        queue.addOperation { [weak self] in
            let a = Engine.analyzeCached(path: path)
            DispatchQueue.main.async { self?.finished(path, a) }
        }
        progressChanged()
    }
    private func finished(_ path: String, _ a: TrackAnalysis?) {
        done += 1
        if let i = store.entries.firstIndex(where: { $0.path == path }) {
            if let a {
                store.entries[i].bpm = a.bpm; store.entries[i].seconds = a.seconds
                if !a.key.isEmpty { store.entries[i].keyTonic = a.key_tonic; store.entries[i].keyMinor = a.key_minor }
            } else { store.entries[i].failed = true }
        }
        // Save and refresh the library at a human pace, not 30 times a second.
        if !saveScheduled {
            saveScheduled = true
            DispatchQueue.main.asyncAfter(deadline: .now() + (isBusy ? 1.0 : 0.05)) { [weak self] in
                guard let self else { return }
                self.saveScheduled = false
                self.save(); self.publish()
            }
        }
        progressChanged()
        if !isBusy { Log.write(String(format: "library: %d songs analyzed in %.1f s", total, Date().timeIntervalSince(started))) }
    }
    private var saveScheduled = false

    /// Stops the queue (what remains is analyzed the next time the app opens).
    func cancel() {
        queue.cancelAllOperations()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
            guard let self else { return }
            self.total = 0; self.done = 0
            self.progressChanged()
        }
    }

    private func progressChanged() { NotificationCenter.default.post(name: .libraryProgress, object: nil) }

    // MARK: Library

    private func publish() {
        let items = store.entries.enumerated().map { i, e in
            LibraryItem(id: -(i + 1), path: e.path, fileID: e.fileID, title: e.title, artist: e.artist, album: e.album, genre: e.genre,
                        composer: e.composer, label: "", comments: e.comments, year: e.year, user1: "", user2: "", trackNumber: e.trackNumber,
                        rating: 0, bpm: e.bpm ?? 0, keyNote: e.keyTonic, minor: e.keyMinor ?? false, seconds: e.seconds ?? 0,
                        bitrate: e.bitrate, dateAdded: e.dateAdded, categories: [], tweaked: false)
        }
        Session.shared.catalog.setExtra(items)
        NotificationCenter.default.post(name: .libraryChanged, object: nil)
    }
    private func save() {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        if let d = try? JSONEncoder().encode(store) { try? d.write(to: url, options: .atomic) }
    }

    // MARK: Monitored folders (“Automatically add files by monitoring folders”)

    func monitor(_ folders: [URL]) {
        for f in folders where !store.monitored.contains(f.path) { store.monitored.append(f.path) }
        save()
        scanMonitored()
        watch()
    }
    func stopMonitoring(_ path: String) {
        store.monitored.removeAll { $0 == path }
        save()
        watch()
    }
    private func scanMonitored() { add(store.monitored.map { URL(fileURLWithPath: $0) }) }
    private var stream: FSEventStreamRef?
    private func watch() {
        if let s = stream { FSEventStreamStop(s); FSEventStreamInvalidate(s); FSEventStreamRelease(s); stream = nil }
        guard !store.monitored.isEmpty else { return }
        var ctx = FSEventStreamContext(version: 0, info: Unmanaged.passUnretained(self).toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let cb: FSEventStreamCallback = { _, info, _, _, _, _ in
            guard let info else { return }
            let me = Unmanaged<Library8>.fromOpaque(info).takeUnretainedValue()
            DispatchQueue.main.async { me.scanMonitored() }
        }
        stream = FSEventStreamCreate(nil, cb, &ctx, store.monitored as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow), 2.0,
                                     FSEventStreamCreateFlags(kFSEventStreamCreateFlagNone))
        if let s = stream { FSEventStreamSetDispatchQueue(s, .main); FSEventStreamStart(s) }
    }
}

extension Notification.Name {
    static let libraryProgress = Notification.Name("mm8.libraryProgress")
}

extension Engine {
    /// Analysis with disk cache (AnalysisCache): the second time is immediate.
    static func analyzeCached(path: String) -> TrackAnalysis? {
        if let a = AnalysisCache.get(path) { return a }
        guard let a = try? analyze(path: path) else { return nil }
        AnalysisCache.put(path, a)
        return a
    }
}

/// File › Add Files to Library… (AddMusicFilesToLibraryDlg.nib): the original’s three modes.
enum AddFilesDialog {
    static func run() {
        let a = NSAlert()
        a.messageText = "Add Music Files To The Library"
        a.informativeText = "MixMeister supports these music file formats:\nAIFC, AIFF, AIF, M4A, MP3, WAV (and in MixMeister 8 also FLAC)"
        a.addButton(withTitle: "Add files and/or folders...")
        a.addButton(withTitle: "Add a single file...")
        a.addButton(withTitle: "Automatically add files by monitoring folders...")
        a.addButton(withTitle: "Cancel")
        switch a.runModal() {
        case .alertFirstButtonReturn: choose(files: true, folders: true, multiple: true) { Library8.shared.add($0) }
        case .alertSecondButtonReturn: choose(files: true, folders: false, multiple: false) { Library8.shared.add($0) }
        case .alertThirdButtonReturn: monitorDialog()
        default: break
        }
    }
    private static func choose(files: Bool, folders: Bool, multiple: Bool, _ done: ([URL]) -> Void) {
        let p = NSOpenPanel()
        p.canChooseFiles = files
        p.canChooseDirectories = folders
        p.allowsMultipleSelection = multiple
        p.prompt = "Add"
        if p.runModal() == .OK { done(p.urls) }
    }
    /// Monitored folders: current list, add, and stop monitoring.
    private static func monitorDialog() {
        let lib = Library8.shared
        let a = NSAlert()
        a.messageText = "Automatically add files by monitoring folders"
        a.informativeText = lib.monitored.isEmpty ? "No folders are being monitored. New songs that appear in monitored folders are added to the library automatically."
            : "Monitored folders:\n" + lib.monitored.joined(separator: "\n")
        a.addButton(withTitle: "Add Folder...")
        if !lib.monitored.isEmpty { a.addButton(withTitle: "Stop Monitoring All") }
        a.addButton(withTitle: "OK")
        let r = a.runModal()
        if r == .alertFirstButtonReturn { choose(files: false, folders: true, multiple: true) { lib.monitor($0) } }
        else if r == .alertSecondButtonReturn, !lib.monitored.isEmpty { for m in lib.monitored { lib.stopMonitoring(m) } }
    }
}

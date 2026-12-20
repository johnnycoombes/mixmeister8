import AVFoundation
import AppKit
import UniformTypeIdentifiers
import MMNEngine

/// Export the mix (File › Export Playlist to File…, Export Playlist to iTunes…, Burn CD… and
/// the two buttons at the top right of the playlist, as in the original).
///
/// Rendered with the same MixGraph that plays live, in offline mode (faster than
/// real time), in 1024-sample blocks: each block applies volume, EQ and tempo.
enum Exporter {
    enum Kind: Int, CaseIterable {
        case aiff, wav, aac, aiff24, wav24, flac
        var title: String { ["AIFF (16 bits)", "WAV (16 bits)", "AAC (M4A)", "AIFF (24 bits)", "WAV (24 bits)", "FLAC (24 bits, lossless)"][rawValue] }
        var ext: String { ["aif", "wav", "m4a", "aif", "wav", "flac"][rawValue] }
        /// 16 bits: written with TPDF dither (without it, rounding distorts quiet passages).
        var is16: Bool { self == .aiff || self == .wav }
        var settings: [String: Any] {
            let sr = Exporter.sampleRate
            switch self {
            case .aiff, .aiff24: return [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: sr, AVNumberOfChannelsKey: 2,
                                AVLinearPCMBitDepthKey: self == .aiff ? 16 : 24, AVLinearPCMIsBigEndianKey: true, AVLinearPCMIsFloatKey: false]
            case .wav, .wav24: return [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: sr, AVNumberOfChannelsKey: 2,
                               AVLinearPCMBitDepthKey: self == .wav ? 16 : 24, AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsFloatKey: false]
            case .aac: return [AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: sr, AVNumberOfChannelsKey: 2,
                               AVEncoderBitRateKey: 256_000]
            case .flac: return [AVFormatIDKey: kAudioFormatFLAC, AVSampleRateKey: sr, AVNumberOfChannelsKey: 2,
                                AVEncoderBitDepthHintKey: 24]
            }
        }
        /// Approximate space per minute (like the original “Estimated Disk Space Required”).
        var bytesPerMinute: Double { (self == .aac ? 1.9e6 : self == .flac ? 9.5e6 : (is16 ? 10.6e6 : 15.9e6)) * Exporter.sampleRate / 44100 }
    }
    enum Split: Int { case none, songs, labels }

    /// Render sample rate (44.1 or 48 kHz; CD is always 44.1). Set at the start of each export.
    static var sampleRate = 44100.0

    /// Export options new in MixMeister 8.
    struct Options {
        var sampleRate = 44100.0
        /// Normalize loudness to this value (integrated LUFS, EBU R128), without going above −1 dBTP.
        var normalize: Double? = nil
    }
    static var lastReport = ""
    /// Warning for the user after export (e.g. if normalization had to limit a lot).
    static var lastWarning: String?

    /// Measures integrated loudness and true peak of the mix (one render pass).
    static func measure(layout: MixLayout, doc: PLDocument, audioPath: @escaping (Int) -> String?,
                        progress: (Double) -> Bool) throws -> (lufs: Double, truePeak: Double) {
        let m = mmn_loud_new(sampleRate, 2)
        defer { mmn_loud_free(m) }
        try render(layout: layout, doc: doc, audioPath: audioPath, progress: progress) { buf, _ in
            guard let ch = buf.floatChannelData else { return }
            mmn_loud_add(m, ch[0], buf.format.channelCount > 1 ? ch[1] : nil, Int32(buf.frameLength))
        }
        return (mmn_loud_integrated(m), mmn_loud_truepeak_db(m))
    }
    /// Gain to reach `target` LUFS without going above −1 dBTP.
    static func normalizationGain(target: Double, measured: (lufs: Double, truePeak: Double)) -> Double {
        guard measured.lufs.isFinite else { return 1 }
        var g = target - measured.lufs
        if measured.truePeak.isFinite, measured.truePeak + g > -1 { g = -1 - measured.truePeak }
        lastReport = String(format: "measured %.2f LUFS, true peak %.2f dBTP → gain %+.2f dB (target %.1f LUFS)", measured.lufs, measured.truePeak, g, target)
        Log.write("normalization: " + lastReport)
        return pow(10, g / 20)
    }
    static func applyGain(_ b: AVAudioPCMBuffer, _ g: Float) {
        guard g != 1, let ch = b.floatChannelData else { return }
        for c in 0..<Int(b.format.channelCount) { for i in 0..<Int(b.frameLength) { ch[c][i] *= g } }
    }

    /// Cut instants (s of the mix): start of each song or each label.
    static func cuts(_ split: Split, layout: MixLayout, doc: PLDocument) -> [Double] {
        switch split {
        case .none: return [0]
        case .songs:
            return [0] + layout.items.filter { !$0.overlay }.map(\.mixStart).filter { $0 > 0.5 }.sorted()
        case .labels:
            var c: [Double] = [0]
            for it in layout.items where !it.overlay && it.index < doc.tracks.count {
                for m in doc.tracks[it.index].markers(MarkerKind.label) { c.append(it.toMix(Double(m.pos_us) * 1e-6)) }
            }
            return Array(Set(c.map { ($0 * 100).rounded() / 100 })).filter { $0 >= 0 }.sorted()
        }
    }

    /// Renders the mix. `sink` receives each block (stereo, float) and the mix instant.
    ///
    /// Speed: AVAudioEngine’s offline render uses a single core. In parallel, each
    /// track is rendered whole on its own engine (player → tempo → EQ → volume → track
    /// effects, exactly as in the sequential render, never cutting it) and a final pass
    /// sums them and applies master effects and the limiter. `parallel: false` = as before.
    static var parallelDefault = !CommandLine.arguments.contains("--serial")
    static func render(layout: MixLayout, doc: PLDocument, audioPath: @escaping (Int) -> String?, parallel: Bool = parallelDefault,
                       progress: (Double) -> Bool, sink: (AVAudioPCMBuffer, Double) throws -> Void) throws {
        let total = AVAudioFramePosition((layout.total + 0.5) * sampleRate)
        let items = layout.items.filter { !$0.segments.isEmpty && $0.index < doc.tracks.count && audioPath($0.index) != nil }
        if !parallel || items.count < 2 {
            try renderRange(layout: layout, doc: doc, audioPath: audioPath, from: 0, to: total, preroll: 0,
                            progress: { progress(Double($0) / Double(total)) }, sink: sink)
            return
        }
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("mm8-render-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: tmp, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmp) }
        let fmt = AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 2)!
        let lock = NSLock()
        // Each track: from just before it enters until 6 s after it ends (effect tails).
        struct Stem { let item: MixLayout.Item; let from: AVAudioFramePosition; let to: AVAudioFramePosition; let url: URL }
        let stems = items.map { it -> Stem in
            let a = max(0, AVAudioFramePosition((it.mixStart - 0.05) * sampleRate))
            let b = min(total, AVAudioFramePosition((it.mixEnd + 6) * sampleRate))
            return Stem(item: it, from: a, to: max(a + 1, b), url: tmp.appendingPathComponent("\(it.index).caf"))
        }
        let work = Double(stems.reduce(0) { $0 + $1.to - $1.from })
        var done = [AVAudioFramePosition](repeating: 0, count: stems.count)
        var errors: [Error] = []
        var cancelled = false
        let group = DispatchGroup()
        group.enter()
        DispatchQueue.global(qos: .userInitiated).async {
            // Longest first, so a single one is not left at the end.
            let order = stems.indices.sorted { stems[$0].to - stems[$0].from > stems[$1].to - stems[$1].from }
            DispatchQueue.concurrentPerform(iterations: order.count) { k in
                let i = order[k], st = stems[i]
                do {
                    let f = try AVAudioFile(forWriting: st.url, settings: fmt.settings, commonFormat: .pcmFormatFloat32, interleaved: false)
                    try renderRange(layout: layout, doc: doc, audioPath: audioPath, from: st.from, to: st.to, preroll: 0,
                                    only: st.item.index, master: false, progress: { n in
                        lock.lock(); defer { lock.unlock() }
                        done[i] = n
                        return !cancelled
                    }) { buf, _ in try f.write(from: buf) }
                } catch { lock.lock(); errors.append(error); cancelled = true; lock.unlock() }
            }
            group.leave()
        }
        while group.wait(timeout: .now() + 0.2) == .timedOut {
            lock.lock(); let frac = Double(done.reduce(0, +)) / work; lock.unlock()
            if !progress(0.8 * frac) { lock.lock(); cancelled = true; lock.unlock() }
        }
        if cancelled && errors.isEmpty { throw EngineError.message("Cancelled") }
        if let e = errors.first { throw e }

        // Final pass: the rendered tracks, each at its start sample → mixer →
        // master effects → limiter.
        let engine = AVAudioEngine()
        try engine.enableManualRenderingMode(.offline, format: fmt, maximumFrameCount: 1024)
        let g = MixGraph(engine: engine, layout: layout, doc: doc, only: -1, master: true)
        var players: [(AVAudioPlayerNode, AVAudioFile, AVAudioFramePosition)] = []
        for st in stems {
            let f = try AVAudioFile(forReading: st.url, commonFormat: .pcmFormatFloat32, interleaved: false)
            let p = AVAudioPlayerNode()
            engine.attach(p)
            engine.connect(p, to: engine.mainMixerNode, format: f.processingFormat)
            players.append((p, f, st.from))
        }
        g.build(from: 0, audioPath: audioPath)
        for (p, f, at) in players { p.scheduleFile(f, at: AVAudioTime(sampleTime: at, atRate: sampleRate)) }
        try engine.start()
        for (p, _, _) in players { p.play(at: nil) }
        defer {
            engine.stop()
            for (p, _, _) in players { engine.disconnectNodeOutput(p); engine.detach(p) }
            g.teardown()
        }
        let buf = AVAudioPCMBuffer(pcmFormat: engine.manualRenderingFormat, frameCapacity: 1024)!
        let lat = AVAudioFramePosition(g.latencyFrames), end = total + lat
        var k: AVAudioFramePosition = 0
        while k < end {
            let st = try engine.renderOffline(AVAudioFrameCount(min(1024, end - k)), to: buf)
            guard st == .success else { if st == .error { throw EngineError.message("render error") }; continue }
            let got = AVAudioFramePosition(buf.frameLength)
            if k + got > lat {
                let skip = AVAudioFrameCount(max(0, lat - k))
                try sink(skip > 0 ? slice(buf, skip, buf.frameLength - skip) : buf, Double(max(0, k - lat)) / sampleRate)
            }
            k += got
            if k % (1024 * 200) < 1024, !progress(0.8 + 0.2 * Double(k) / Double(end)) { throw EngineError.message("Cancelled") }
        }
    }

    /// Renders mix samples [from, to) with its own engine. Starts `preroll` earlier
    /// (and subtracts limiter delay) so what is delivered matches a sequential render.
    private static func renderRange(layout: MixLayout, doc: PLDocument, audioPath: @escaping (Int) -> String?,
                                    from: AVAudioFramePosition, to: AVAudioFramePosition, preroll: AVAudioFramePosition,
                                    only: Int? = nil, master: Bool = true,
                                    progress: (AVAudioFramePosition) -> Bool, sink: (AVAudioPCMBuffer, Double) throws -> Void) throws {
        let engine = AVAudioEngine()
        let fmt = AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 2)!
        try engine.enableManualRenderingMode(.offline, format: fmt, maximumFrameCount: 1024)
        let start = max(0, from - preroll)
        let t0 = Double(start) / sampleRate
        let g = MixGraph(engine: engine, layout: layout, doc: doc, only: only, master: master)
        guard g.build(from: t0, audioPath: audioPath) > 0 || from > 0 || only != nil else { throw EngineError.message("Audio for no track could be found.") }
        g.schedule(from: t0)
        g.update(at: t0)
        try engine.start()
        g.start(at: nil)
        defer { engine.stop(); g.teardown() }   // stop first: the graph cannot be torn down while the engine is running
        let buf = AVAudioPCMBuffer(pcmFormat: engine.manualRenderingFormat, frameCapacity: 1024)!
        // Render sample k = mix instant start + (k − lat).
        let lat = AVAudioFramePosition(g.latencyFrames)
        let skipTo = (from - start) + lat, end = (to - start) + lat
        var k: AVAudioFramePosition = 0
        while k < end {
            g.update(at: t0 + Double(k) / sampleRate)
            let want = AVAudioFrameCount(min(1024, end - k))
            let st = try engine.renderOffline(want, to: buf)
            guard st == .success else { if st == .error { throw EngineError.message("render error") }; continue }
            let got = AVAudioFramePosition(buf.frameLength)
            if k + got > skipTo {
                let skip = AVAudioFrameCount(max(0, skipTo - k))
                try sink(skip > 0 ? slice(buf, skip, buf.frameLength - skip) : buf, Double(from + max(0, k - skipTo)) / sampleRate)
            }
            k += got
            if !progress(max(0, k - skipTo)) { throw EngineError.message("Cancelled") }
        }
    }

    /// Exports to one or more files. Returns the files written.
    static func toFiles(base: URL, kind: Kind, split: Split, options: Options = Options(), progress: (Double) -> Bool) throws -> [URL] {
        let s = Session.shared
        let layout = s.layout, doc = s.doc
        sampleRate = options.sampleRate
        lastReport = ""
        lastWarning = nil
        var gain: Float = 1
        var prog = progress
        defer { MixGraph.exportPreGainDB = 0; MixGraph.exportCeilingDB = nil }
        if let target = options.normalize {
            let path: (Int) -> String? = { s.audioPath($0) }
            let m = try measure(layout: layout, doc: doc, audioPath: path) { progress(0.3 * $0) }
            let g = target - m.lufs
            if g <= 0 || m.truePeak + g <= -1 {
                // A clean gain after the render is enough.
                gain = Float(normalizationGain(target: target, measured: m))
                prog = { progress(0.3 + 0.7 * $0) }
            } else {
                // Gain must rise more than the peak allows: gain goes before the limiter (ceiling
                // −1.5 dBFS, so true peak does not exceed −1 dBTP). The limiter compresses: loudness grows less than the gain, so the
                // gain is found by the secant method (up to 3 measures, stopping within ±0.2 LU).
                MixGraph.exportCeilingDB = -1.5
                // (the initial measure used the normal limiter, so it does not enter the secant: the
                // first step uses slope 1 and later ones use the last two measures with ceiling −1.5)
                var prev: (g: Double, l: Double)? = nil
                var g1 = g, l1 = m.lufs
                for k in 0..<3 {
                    MixGraph.exportPreGainDB = g1
                    l1 = try measure(layout: layout, doc: doc, audioPath: path) { progress(0.3 + 0.15 * (Double(k) + $0)) }.lufs
                    Log.write(String(format: "normalization: +%.2f dB before the limiter → %.2f LUFS", g1, l1))
                    if abs(target - l1) <= 0.2 || !l1.isFinite { break }
                    var slope = 1.0
                    if let p = prev, abs(g1 - p.g) > 0.01 { slope = min(1.5, max(0.05, (l1 - p.l) / (g1 - p.g))) }
                    prev = (g1, l1)
                    let g2 = min(24, max(0, g1 + (target - l1) / slope))
                    g1 = g2
                    MixGraph.exportPreGainDB = g1
                }
                lastReport = String(format: "measured %.2f LUFS (true peak %.2f dBTP); gain before the limiter %+.2f dB (ceiling −1.5 dBFS) for %.1f LUFS",
                                    m.lufs, m.truePeak, MixGraph.exportPreGainDB, target)
                Log.write("normalization: " + lastReport)
                // How much the limiter cuts (applied gain − loudness gained, ≈ target − measured).
                let squash = MixGraph.exportPreGainDB - (target - m.lufs)
                if squash > 6 {
                    lastWarning = String(format: "To reach %.0f LUFS the limiter had to cut about %.0f dB of peaks, because the mix peaks were already near maximum (%.1f LUFS with true peak %.1f dBTP). It may sound squashed; a lower target will keep the punch.", target, squash, m.lufs, m.truePeak)
                    Log.write("normalization: warning, limiting of \(String(format: "%.1f", squash)) dB")
                }
                prog = { progress(0.75 + 0.25 * $0) }
            }
        }
        let cuts = Self.cuts(split, layout: layout, doc: doc)
        let stem = base.deletingPathExtension().lastPathComponent
        let dir = base.deletingLastPathComponent()
        var urls: [URL] = []
        var file: AVAudioFile?
        var next = 1
        func open(_ i: Int) throws {
            let name = cuts.count > 1 ? String(format: "%@ %02d.%@", stem, i, kind.ext) : "\(stem).\(kind.ext)"
            let u = dir.appendingPathComponent(name)
            try? FileManager.default.removeItem(at: u)
            file = try AVAudioFile(forWriting: u, settings: kind.settings, commonFormat: kind.is16 ? .pcmFormatInt16 : .pcmFormatFloat32, interleaved: false)
            urls.append(u)
        }
        try open(1)
        var dither = Dither()
        try render(layout: layout, doc: doc, audioPath: { s.audioPath($0) }, progress: prog) { fbuf, t in
            applyGain(fbuf, gain)
            let buf = kind.is16 ? dither.toInt16(fbuf) : fbuf
            // Is there a cut inside this block?
            let len = Double(buf.frameLength) / sampleRate
            if next < cuts.count, cuts[next] < t + len {
                let k = AVAudioFrameCount(max(0, min(Double(buf.frameLength), (cuts[next] - t) * sampleRate)))
                if k > 0 { try file?.write(from: slice(buf, 0, k)) }
                next += 1
                try open(next)
                if k < buf.frameLength { try file?.write(from: slice(buf, k, buf.frameLength - k)) }
            } else {
                try file?.write(from: buf)
            }
        }
        file = nil
        return urls
    }

    static func slice(_ b: AVAudioPCMBuffer, _ from: AVAudioFrameCount, _ count: AVAudioFrameCount) -> AVAudioPCMBuffer {
        let out = AVAudioPCMBuffer(pcmFormat: b.format, frameCapacity: count)!
        out.frameLength = count
        for c in 0..<Int(b.format.channelCount) {
            if let f = b.floatChannelData, let o = out.floatChannelData {
                memcpy(o[c], f[c] + Int(from), Int(count) * MemoryLayout<Float>.size)
            } else if let f = b.int16ChannelData, let o = out.int16ChannelData {
                memcpy(o[c], f[c] + Int(from), Int(count) * MemoryLayout<Int16>.size)
            }
        }
        return out
    }

    /// Gapless audio CD image: a BIN (16-bit PCM, 44.1 kHz) and its CUE with a track at
    /// each cut, aligned to CD sectors (588 samples = 1/75 s).
    static func cdImage(dir: URL, split: Split, progress: (Double) -> Bool) throws -> URL {
        let s = Session.shared
        let layout = s.layout, doc = s.doc
        sampleRate = 44100
        if layout.total > 80 * 60 { throw EngineError.message(String(format: "The mix is %d:%02d long and does not fit on a CD (80 minutes maximum).", Int(layout.total) / 60, Int(layout.total) % 60)) }
        let bin = dir.appendingPathComponent("mezcla.bin"), cue = dir.appendingPathComponent("mezcla.cue")
        FileManager.default.createFile(atPath: bin.path, contents: nil)
        let h = try FileHandle(forWritingTo: bin)
        defer { try? h.close() }
        var pcm = [Int16]()
        var dither = Dither()
        try render(layout: layout, doc: doc, audioPath: { s.audioPath($0) }, progress: progress) { buf, _ in
            let n = Int(buf.frameLength)
            pcm.removeAll(keepingCapacity: true)
            let l = buf.floatChannelData![0], r = buf.floatChannelData![1]
            for i in 0..<n {
                pcm.append(dither.sample(l[i]).littleEndian)
                pcm.append(dither.sample(r[i]).littleEndian)
            }
            pcm.withUnsafeBytes { h.write(Data($0)) }
        }
        // Pad to a full sector (2352 bytes).
        let size = (try? FileManager.default.attributesOfItem(atPath: bin.path)[.size] as? Int) ?? 0
        if size % 2352 != 0 { h.write(Data(count: 2352 - size % 2352)) }
        var text = "FILE \"mezcla.bin\" BINARY\n"
        let names = layout.items.filter { !$0.overlay }.sorted { $0.mixStart < $1.mixStart }.map { doc.tracks[$0.index].title }
        for (i, c) in cuts(split, layout: layout, doc: doc).prefix(99).enumerated() {
            let frames = Int((c * 75).rounded())
            text += String(format: "  TRACK %02d AUDIO\n", i + 1)
            if split == .songs, i < names.count { text += "    TITLE \"\(names[i].replacingOccurrences(of: "\"", with: "'"))\"\n" }
            text += String(format: "    INDEX 01 %02d:%02d:%02d\n", frames / 75 / 60, (frames / 75) % 60, frames % 75)
        }
        try text.write(to: cue, atomically: true, encoding: .utf8)
        return cue
    }

    /// Is there a burner? (drutil list)
    static func burner() -> String? {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/drutil")
        p.arguments = ["list"]
        let pipe = Pipe()
        p.standardOutput = pipe
        try? p.run()
        p.waitUntilExit()
        let out = String(decoding: pipe.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        let lines = out.split(separator: "\n").dropFirst()
        return lines.first.map { $0.split(separator: " ").filter { !$0.isEmpty }.prefix(3).joined(separator: " ") }
    }
}

// MARK: - Dialogs (the original ones: FileOrDeviceDlg, SavePlaylistAudio, CdBurnerDlg, ProgressStatus)

final class ExportUI: NSObject {
    static let shared = ExportUI()
    private var progressWindow: NSPanel?
    private var bar: NSProgressIndicator?
    private var cancelled = false

    /// “Export playlist to a file or iTunes” button: FileOrDeviceDlg.
    func chooseFileOrDevice() {
        let a = NSAlert()
        a.messageText = "What would you like to do?"
        let m = NSMatrixLike(["Export my playlist to one or more files", "Export my playlist to iTunes"])
        a.accessoryView = m.view
        a.addButton(withTitle: "Continue")
        a.addButton(withTitle: "Cancel")
        guard a.runModal() == .alertFirstButtonReturn else { return }
        m.selected == 0 ? exportToFile() : exportToMusic()
    }

    /// File › Export Playlist to File…: save with type, format and split (SavePlaylistAudio).
    func exportToFile() {
        guard ready() else { return }
        let p = NSSavePanel()
        p.nameFieldStringValue = (Session.shared.title as NSString).deletingPathExtension
        let acc = NSView(frame: NSRect(x: 0, y: 0, width: 460, height: 156))
        let typeL = NSTextField(labelWithString: "Save as type:"); typeL.frame = NSRect(x: 10, y: 126, width: 120, height: 18)
        let type = NSPopUpButton(frame: NSRect(x: 135, y: 122, width: 230, height: 26)); type.addItems(withTitles: Exporter.Kind.allCases.map(\.title))
        let d = UserDefaults.standard
        type.selectItem(at: d.integer(forKey: "MM8 Export Kind"))
        // New in MixMeister 8: sample rate and loudness normalization.
        let srL = NSTextField(labelWithString: "Sample rate:"); srL.frame = NSRect(x: 10, y: 96, width: 120, height: 18)
        let sr = NSPopUpButton(frame: NSRect(x: 135, y: 92, width: 230, height: 26)); sr.addItems(withTitles: ["44.1 kHz (CD)", "48 kHz (video)"])
        sr.selectItem(at: d.double(forKey: "MM8 Export Rate") == 48000 ? 1 : 0)
        let nL = NSTextField(labelWithString: "Normalize:"); nL.frame = NSRect(x: 10, y: 66, width: 120, height: 18)
        let norm = NSPopUpButton(frame: NSRect(x: 135, y: 62, width: 230, height: 26))
        norm.addItems(withTitles: Self.normTargets.map(\.0))
        norm.selectItem(at: d.integer(forKey: "MM8 Export Normalize"))
        sr.target = self; sr.action = #selector(typeChanged); ratePop = sr
        let splitB = NSButton(checkboxWithTitle: "Create separate files for:", target: nil, action: nil); splitB.frame = NSRect(x: 10, y: 36, width: 200, height: 20)
        let which = NSMatrixLike(["Each song", "Each track using label markers"]); which.view.frame.origin = NSPoint(x: 210, y: 6)
        let size = NSTextField(labelWithString: ""); size.frame = NSRect(x: 10, y: 6, width: 200, height: 18); size.textColor = .secondaryLabelColor
        typePop = type; sizeLabel = size; panel = p
        type.target = self; type.action = #selector(typeChanged)
        [typeL, type, srL, sr, nL, norm, splitB, which.view, size].forEach { acc.addSubview($0) }
        p.accessoryView = acc
        p.allowsOtherFileTypes = true
        typeChanged()
        guard p.runModal() == .OK, let url = p.url else { return }
        let kind = Exporter.Kind(rawValue: type.indexOfSelectedItem) ?? .aiff
        let split: Exporter.Split = splitB.state == .on ? (which.selected == 0 ? .songs : .labels) : .none
        var opt = Exporter.Options()
        opt.sampleRate = sr.indexOfSelectedItem == 1 ? 48000 : 44100
        opt.normalize = Self.normTargets[max(0, norm.indexOfSelectedItem)].1
        d.set(type.indexOfSelectedItem, forKey: "MM8 Export Kind")
        d.set(opt.sampleRate, forKey: "MM8 Export Rate")
        d.set(norm.indexOfSelectedItem, forKey: "MM8 Export Normalize")
        run(opt.normalize == nil ? "Exporting the mix…" : "Measuring loudness and exporting…",
            work: { prog in try Exporter.toFiles(base: url, kind: kind, split: split, options: opt, progress: prog) }) { urls in
            NSWorkspace.shared.activateFileViewerSelecting(urls)
            if let w = Exporter.lastWarning {
                let a = NSAlert()
                a.messageText = "Export finished, with a loudness warning"
                a.informativeText = w
                a.runModal()
            }
        }
    }
    private weak var typePop: NSPopUpButton?
    private weak var ratePop: NSPopUpButton?
    static let normTargets: [(String, Double?)] = [("No", nil), ("−14 LUFS (streaming)", -14), ("−11 LUFS", -11), ("−9 LUFS (club)", -9), ("−16 LUFS (podcast)", -16)]
    private weak var sizeLabel: NSTextField?
    private weak var panel: NSSavePanel?
    @objc private func typeChanged() {
        let k = Exporter.Kind(rawValue: typePop?.indexOfSelectedItem ?? 0) ?? .aiff
        Exporter.sampleRate = ratePop?.indexOfSelectedItem == 1 ? 48000 : 44100
        panel?.allowedContentTypes = [UTType(filenameExtension: k.ext) ?? .audio]
        sizeLabel?.stringValue = String(format: "Estimated Disk Space Required: %.0f MB", Session.shared.layout.total / 60 * k.bytesPerMinute / 1e6)
    }

    /// File › Export Playlist to iTunes…: SaveToDevice (artist and title) and added to Music.
    func exportToMusic() {
        guard ready() else { return }
        let a = NSAlert()
        a.messageText = "Name your mix for iTunes:"
        let v = NSView(frame: NSRect(x: 0, y: 0, width: 320, height: 56))
        let artist = NSTextField(frame: NSRect(x: 60, y: 30, width: 260, height: 22)); artist.stringValue = "MixMeister 8"
        let title = NSTextField(frame: NSRect(x: 60, y: 2, width: 260, height: 22)); title.stringValue = (Session.shared.title as NSString).deletingPathExtension
        let l1 = NSTextField(labelWithString: "Artist:"); l1.frame = NSRect(x: 0, y: 32, width: 58, height: 18)
        let l2 = NSTextField(labelWithString: "Title:"); l2.frame = NSRect(x: 0, y: 4, width: 58, height: 18)
        [artist, title, l1, l2].forEach { v.addSubview($0) }
        a.accessoryView = v
        a.addButton(withTitle: "Save"); a.addButton(withTitle: "Cancel")
        guard a.runModal() == .alertFirstButtonReturn else { return }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("MixMeister8-export-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let base = dir.appendingPathComponent("\(artist.stringValue) - \(title.stringValue).m4a")
        run("Preparing the mix for Music…", work: { prog in try Exporter.toFiles(base: base, kind: .aac, split: .none, progress: prog) }) { urls in
            for u in urls {
                let p = Process()
                p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
                p.arguments = ["-a", "Music", u.path]
                try? p.run()
            }
        }
    }

    /// File › Burn CD… and the “Burn Playlist onto an Audio CD” button (CdBurnerDlg).
    func burnCD() {
        guard ready() else { return }
        let L = Session.shared.layout
        let a = NSAlert()
        a.messageText = "Burn Playlist onto an Audio CD"
        a.informativeText = String(format: "Mix duration: %d:%02d (fits an 80 min CD if it does not exceed 80:00).\nInsert a blank CD-R.", Int(L.total) / 60, Int(L.total) % 60)
        let m = NSMatrixLike(["Automatically split into tracks", "Split into tracks at Label Markers"])
        let l = NSTextField(labelWithString: "Layout Options:"); l.frame = NSRect(x: 0, y: 50, width: 200, height: 18)
        let v = NSView(frame: NSRect(x: 0, y: 0, width: 320, height: 70)); v.addSubview(l); v.addSubview(m.view)
        a.accessoryView = v
        a.addButton(withTitle: "Continue"); a.addButton(withTitle: "Cancel")
        guard a.runModal() == .alertFirstButtonReturn else { return }
        let split: Exporter.Split = m.selected == 0 ? .songs : .labels
        guard let drive = Exporter.burner() else {
            let e = NSAlert()
            e.messageText = "No CD burner is connected"
            e.informativeText = "Connect a CD/DVD burner (for example an external USB drive) and try again. If you want, a CD image (CUE/BIN) can be saved to burn later."
            e.addButton(withTitle: "Save CUE/BIN Image…"); e.addButton(withTitle: "Cancel")
            if e.runModal() == .alertFirstButtonReturn {
                let p = NSOpenPanel(); p.canChooseDirectories = true; p.canChooseFiles = false; p.canCreateDirectories = true; p.prompt = "Save Here"
                guard p.runModal() == .OK, let dir = p.url else { return }
                run("Creating the CD image…", work: { prog in [try Exporter.cdImage(dir: dir, split: split, progress: prog)] }) { urls in
                    NSWorkspace.shared.activateFileViewerSelecting(urls)
                }
            }
            return
        }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("MixMeister8-cd-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        run("Preparing the CD (\(drive))…", work: { prog in [try Exporter.cdImage(dir: dir, split: split, progress: prog)] }) { urls in
            guard let cue = urls.first else { return }
            self.run("Burning the CD…", work: { _ in
                let p = Process()
                p.executableURL = URL(fileURLWithPath: "/usr/bin/drutil")
                p.arguments = ["burn", "-noverify", "-eject", cue.path]
                let err = Pipe(); p.standardError = err; p.standardOutput = err
                try p.run(); p.waitUntilExit()
                try? FileManager.default.removeItem(at: dir)          // as in the original: deletes the temporaries
                if p.terminationStatus != 0 { throw EngineError.message(String(decoding: err.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)) }
                return [cue]
            }) { _ in
                let ok = NSAlert(); ok.messageText = "CD burned"; ok.runModal()
            }
        }
    }

    private func ready() -> Bool {
        if Session.shared.doc.tracks.isEmpty {
            let a = NSAlert(); a.messageText = "The playlist is empty"; a.runModal(); return false
        }
        Player.shared.pause()
        return true
    }

    /// Progress window with Cancel (original ProgressStatus); work runs in the background.
    private func run(_ text: String, work: @escaping ((Double) -> Bool) throws -> [URL], done: @escaping ([URL]) -> Void) {
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 380, height: 110), styleMask: [.titled], backing: .buffered, defer: false)
        panel.title = "Status"
        let l = NSTextField(labelWithString: text); l.frame = NSRect(x: 20, y: 70, width: 340, height: 18)
        let b = NSProgressIndicator(frame: NSRect(x: 20, y: 44, width: 340, height: 20)); b.isIndeterminate = false; b.maxValue = 1
        let c = NSButton(title: "Cancel", target: self, action: #selector(cancel)); c.frame = NSRect(x: 280, y: 8, width: 80, height: 28)
        [l, b, c].forEach { panel.contentView?.addSubview($0) }
        panel.center()
        panel.makeKeyAndOrderFront(nil)
        progressWindow = panel; bar = b; cancelled = false
        DispatchQueue.global(qos: .userInitiated).async {
            let t0 = Date()
            do {
                let urls = try work { f in
                    DispatchQueue.main.async { self.bar?.doubleValue = f }
                    return !self.cancelled
                }
                Log.write("\(text) done in \(String(format: "%.1f", Date().timeIntervalSince(t0))) s → \(urls.map(\.lastPathComponent))")
                DispatchQueue.main.async { panel.orderOut(nil); done(urls) }
            } catch {
                Log.write("\(text) ERROR: \(error.localizedDescription)")
                DispatchQueue.main.async {
                    panel.orderOut(nil)
                    if !self.cancelled { let a = NSAlert(); a.messageText = "Could not finish"; a.informativeText = error.localizedDescription; a.runModal() }
                }
            }
        }
    }
    @objc private func cancel() { cancelled = true }
}

/// Group of radio buttons (the original NSMatrix radios).
final class NSMatrixLike: NSObject {
    let view: NSView
    private var buttons: [NSButton] = []
    var selected: Int { buttons.firstIndex { $0.state == .on } ?? 0 }
    init(_ titles: [String]) {
        view = NSView(frame: NSRect(x: 0, y: 0, width: 320, height: CGFloat(titles.count) * 22 + 4))
        super.init()
        for (i, t) in titles.enumerated() {
            let b = NSButton(radioButtonWithTitle: t, target: self, action: #selector(pick(_:)))
            b.frame = NSRect(x: 0, y: CGFloat(titles.count - 1 - i) * 22 + 2, width: 320, height: 20)
            b.state = i == 0 ? .on : .off
            view.addSubview(b)
            buttons.append(b)
        }
    }
    @objc private func pick(_ s: NSButton) { for b in buttons { b.state = b === s ? .on : .off } }
}

/// Convert to 16 bits with TPDF dither (±1 LSB, triangular noise) and rounding: quantization error
/// becomes white noise at −96 dB instead of signal-correlated distortion.
struct Dither {
    private var state: UInt64 = 0x9E37_79B9_7F4A_7C15
    private mutating func rand() -> Float {
        state ^= state << 13; state ^= state >> 7; state ^= state << 17
        return Float(state >> 40) / Float(1 << 24)       // 0..1
    }
    mutating func sample(_ x: Float) -> Int16 {
        let v = max(-1, min(1, x)) * 32767 + (rand() - rand())
        return Int16(max(-32768, min(32767, v.rounded())))
    }
    mutating func toInt16(_ b: AVAudioPCMBuffer) -> AVAudioPCMBuffer {
        let fmt = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: b.format.sampleRate, channels: b.format.channelCount, interleaved: false)!
        let out = AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: b.frameLength)!
        out.frameLength = b.frameLength
        guard let src = b.floatChannelData, let dst = out.int16ChannelData else { return out }
        for c in 0..<Int(b.format.channelCount) { for i in 0..<Int(b.frameLength) { dst[c][i] = sample(src[c][i]) } }
        return out
    }
}

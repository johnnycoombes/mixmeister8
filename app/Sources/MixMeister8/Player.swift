import AVFoundation
import AppKit
import AudioToolbox
import MMNEngine

extension Notification.Name {
    static let playerTick = Notification.Name("mm8.playerTick")
    static let playerState = Notification.Name("mm8.playerState")
}

/// Diagnostic log: ~/Library/Logs/MixMeister 8.log
enum Log {
    static let url = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/MixMeister 8.log")
    private static let q = DispatchQueue(label: "mm8.log")
    static func write(_ s: String) {
        let line = "\(Date()) \(s)\n"
        q.async {
            if let h = try? FileHandle(forWritingTo: url) { h.seekToEndOfFile(); h.write(Data(line.utf8)); try? h.close() }
            else { try? line.write(to: url, atomically: true, encoding: .utf8) }
        }
    }
}

/// The mix as an audio graph: per track, player → [tempo change without pitch change] →
/// [3-band equalizer] → click-free gain → effects → mixer → master effects →
/// limiter → output. Live playback and export (file or CD) use it the same way, so
/// what is exported is exactly what is heard.
///
/// Quality: a track playing at its own tempo and pitch does not go through the tempo changer, and with no
/// EQ markers it does not go through the equalizer; at 0 dB gain does not touch it and the limiter only
/// acts above −0.3 dBFS: the track reaches the output bit-identical.
final class MixGraph {
    struct Chain {
        let index: Int
        let player = AVAudioPlayerNode()
        var pitch: AVAudioUnitTimePitch?          // only if the track changes tempo or pitch
        var eq: AVAudioUnitEQ?                     // only if it has EQ markers
        var gain: AVAudioUnitEffect?               // click-free volume (engine DSP)
        var gainParam: AUParameter?
        let file: AVAudioFile
        let item: MixLayout.Item
        let volume: [(t: Double, db: Double)]      // by position in the audio (s)
        let bass: [(t: Double, db: Double)], mid: [(t: Double, db: Double)], treble: [(t: Double, db: Double)]
        var fx: [FxSlot] = []
        let sync = Sync()
        /// Samples to subtract from a playlist position (MixMeister 7.8 timeline)
        /// to read it in the file with AVAudioFile (MP3s differ; see Engine.mmOffset).
        var lead: AVAudioFramePosition = 0
    }
    /// Tempo-change sync. AUNewTimePitch advances by whole input hops of
    /// 4096/overlap samples, so the real rate is round(H·v)/H and a track with changed tempo
    /// drifted (measured: 0.98 → +0.047 %, 1.0417 → −0.063 %, 1.10 → −0.036 %;
    /// up to 150 ms in 5 minutes). The audio it actually consumes is counted (with that
    /// model) against where it should be, and each block requests the rate that corrects it: it alternates
    /// between the two neighboring hops and the offset stays below one hop (~3 ms).
    final class Sync { var from = 0.0, idle = 0.0, accNow = 0.0, idleRate = 1.0, consumed = 0.0, lastMix = Double.nan, lastRate = 1.0, hop = 256.0 }
    static var servo = !CommandLine.arguments.contains("--noservo")
    private func expected(_ c: Chain, at t: Double) -> Double {
        let s = c.sync, item = c.item
        if t >= item.mixStart { return s.idle + (item.toSource(t) - s.accNow) }
        return max(0, s.idle - (item.mixStart - t) * s.idleRate)
    }
    /// Real AUNewTimePitch rate for a requested rate.
    static func effectiveRate(_ r: Double, hop: Double) -> Double { (r * hop).rounded() / hop }
    /// A connected effect: its node and its automation (track markers 0x08000000).
    final class FxSlot {
        let slot: UInt32
        let node: AVAudioUnitEffect
        let type: FxType
        var resolved: FxCatalog.Resolved
        var auto: [(param: Int, env: [(t: Double, db: Double)])] = []
        var airMap: [Int: (Int, (Double) -> Double)]?
        init(slot: UInt32, node: AVAudioUnitEffect, type: FxType, resolved: FxCatalog.Resolved) {
            self.slot = slot; self.node = node; self.type = type; self.resolved = resolved
        }
    }
    let engine: AVAudioEngine
    private(set) var chains: [Chain] = []
    /// Master limiter (engine DSP, 1.5 ms lookahead): below −0.3 dBFS it does not
    /// touch the audio; it keeps overlaps from clipping.
    private let limiter = AVAudioUnitEffect(audioComponentDescription: FxCatalog.dspDescription(MMN_FX_LIMITER))
    /// Final output (after the limiter): what Record Mix records.
    var outputTapNode: AVAudioNode { limiter }
    /// Limiter delay in samples (export subtracts it).
    var latencyFrames: Int { master ? 66 : 0 }
    /// Only one track (parallel export: one track per engine) and without the master section.
    let only: Int?
    let master: Bool
    let layout: MixLayout
    private(set) var doc: PLDocument
    private var masterFx: [FxSlot] = []
    /// Where effect nodes come from: live, from FxPool (they persist between playbacks
    /// and the control panel acts on them); on export, new nodes.
    let fxNode: (PLEffect, FxType) -> AVAudioUnitEffect?

    init(engine: AVAudioEngine, layout: MixLayout, doc: PLDocument, only: Int? = nil, master: Bool = true,
         fxNode: @escaping (PLEffect, FxType) -> AVAudioUnitEffect? = { _, t in FxHost.makeNode(t) }) {
        self.engine = engine; self.layout = layout; self.doc = doc; self.fxNode = fxNode
        self.only = only; self.master = master
    }

    private func makeSlots(_ effects: [PLEffect]) -> [FxSlot] {
        effects.compactMap { e in
            let r = FxCatalog.resolve(e)
            guard let t = r.type, let n = fxNode(e, t) else { return nil }
            FxHost.apply(e, r, to: n)
            let s = FxSlot(slot: e.slot, node: n, type: t, resolved: r)
            s.airMap = AirEffects.map(e)
            return s
        }
    }
    static var logFx = CommandLine.arguments.contains("--logfx")
    private static func automation(_ t: PLTrack, _ slots: [FxSlot]) {
        for s in slots {
            var byParam: [Int: [(t: Double, db: Double)]] = [:]
            for m in t.markers where m.type == MarkerKind.effectParam && m.flag >> 12 == s.slot {
                byParam[Int(m.flag & 0xFFF), default: []].append((Double(m.pos_us) * 1e-6, m.value))
            }
            s.auto = byParam.map { ($0.key, $0.value.stableSorted { $0.t < $1.t }) }
            if !s.auto.isEmpty { Log.write("effect \(s.type.name) instance \(s.slot) (\(s.resolved.native ? "native" : "substitute")): automation " + s.auto.map { "p\($0.param)×\($0.env.count)" }.joined(separator: " ")) }
        }
    }

    /// Creates chains for tracks still playing after `from`. Returns how many.
    @discardableResult
    func build(from: Double, audioPath: @escaping (Int) -> String?, horizon: Double? = nil) -> Int {
        pendingPath = audioPath
        for item in layout.items where item.mixEnd > from && !item.segments.isEmpty && (only == nil || only == item.index) {
            // Live, only tracks that enter soon are mounted; the rest, as they approach (extend).
            if let h = horizon, item.mixStart > from + h { pending.append(item); continue }
            if let c = makeChain(item, audioPath: audioPath) { chains.append(c) }
        }
        return finishBuild()
    }

    // MARK: Per-track mount (live, only those near the cursor)

    private var pending: [MixLayout.Item] = []
    private var pendingPath: ((Int) -> String?)?
    /// Tracks mounted right now (diagnostics).
    var chainCount: Int { chains.count }
    var hasAudio: Bool { !chains.isEmpty || !pending.isEmpty }

    /// Mounts tracks that enter in the next `lead` s and unmounts those that ended more than
    /// 8 s ago (so effect tails can play). `startAt` gives the mix instant and the
    /// clock time when a new player can start.
    func extend(at mix: Double, lead: Double = 20, startAt: () -> (mix: Double, when: AVAudioTime)) {
        let ready = pending.filter { $0.mixStart < mix + lead }
        if !ready.isEmpty, let path = pendingPath {
            pending.removeAll { p in ready.contains { $0.index == p.index } }
            for item in ready {
                guard let c = makeChain(item, audioPath: path) else { continue }
                let s = startAt()
                scheduleChain(c, from: s.mix)
                c.player.play(at: s.when)
                chains.append(c)
                Log.write(String(format: "mounted track %d (enters at %.1f s; %d mounted)", item.index + 1, item.mixStart, chains.count))
            }
        }
        let done = chains.filter { mix > $0.item.mixEnd + 8 }
        for c in done { unmount(c) }
        if !done.isEmpty { chains.removeAll { c in done.contains { $0.index == c.index } } }
    }
    private func unmount(_ c: Chain) {
        c.player.stop()
        for n in [c.player, c.pitch, c.eq, c.gain].compactMap({ $0 as AVAudioNode? }) + c.fx.map(\.node) {
            engine.disconnectNodeOutput(n); engine.detach(n)
        }
        for f in c.fx { f.node.reset() }
    }

    private func makeChain(_ item: MixLayout.Item, audioPath: (Int) -> String?) -> Chain? {
            guard item.index < doc.tracks.count, let path = audioPath(item.index),
                  let file = try? AVAudioFile(forReading: URL(fileURLWithPath: path)) else { return nil }
            let t = doc.tracks[item.index]
            func env(_ kinds: [UInt32]) -> [(t: Double, db: Double)] {
                t.markers.filter { kinds.contains($0.type) }.map { (Double($0.pos_us) * 1e-6, $0.value) }.stableSorted { $0.t < $1.t }
            }
            var c = Chain(index: item.index, file: file, item: item,
                          volume: env([MarkerKind.volume, MarkerKind.autoVolume, MarkerKind.autoVolumeIn]),
                          bass: env([MarkerKind.bass]), mid: env([MarkerKind.mid]), treble: env([MarkerKind.treble]))
            c.lead = Engine.mmOffset(path, rate: file.processingFormat.sampleRate)
            c.fx = makeSlots(t.effects)
            Self.automation(t, c.fx)
            // Does it always play at its own tempo and pitch? Then the tempo changer is not needed.
            let constantRate = !item.overlay && t.markers(MarkerKind.tempo).isEmpty
                && abs(MixLayout.ownTempo(t) - MixLayout.audioTempo(t)) < 1e-6 && t.key_semitones == 0
            if !constantRate || Self.forceTimePitch {
                let p = AVAudioUnitTimePitch()
                p.pitch = Float(t.key_semitones * 100)      // Track Settings › Key Adjustment (cents)
                p.overlap = Self.timePitchOverlap
                c.pitch = p
            }
            if !(c.bass.isEmpty && c.mid.isEmpty && c.treble.isEmpty) {
                let e = AVAudioUnitEQ(numberOfBands: 3)
                let b = e.bands
                b[0].filterType = .lowShelf; b[0].frequency = 120; b[0].bypass = false
                b[1].filterType = .parametric; b[1].frequency = 1000; b[1].bandwidth = 1.5; b[1].bypass = false
                b[2].filterType = .highShelf; b[2].frequency = 6000; b[2].bypass = false
                for k in 0..<3 { b[k].gain = 0 }
                c.eq = e
            }
            let g = AVAudioUnitEffect(audioComponentDescription: FxCatalog.dspDescription(MMN_FX_GAIN))
            c.gain = g
            c.gainParam = g.auAudioUnit.parameterTree?.parameter(withAddress: 0)
            let fmt = file.processingFormat
            // player → [tempo] → [EQ] → gain → effects (left to right) → mixer
            var last: AVAudioNode = c.player
            engine.attach(c.player)
            for n in [c.pitch, c.eq, c.gain].compactMap({ $0 as AVAudioNode? }) + c.fx.map(\.node) {
                engine.attach(n)
                engine.connect(last, to: n, format: fmt)
                last = n
            }
            engine.connect(last, to: engine.mainMixerNode, format: fmt)
            return c
    }

    /// Normalized export: gain before the limiter and its ceiling (dBFS).
    static var exportPreGainDB = 0.0
    static var exportCeilingDB: Double? = nil

    private func finishBuild() -> Int {
        guard master else { return chains.count }
        engine.mainMixerNode.outputVolume = Float(pow(10, (doc.master_gain_db + Self.exportPreGainDB) / 20))
        if let c = Self.exportCeilingDB { limiter.auAudioUnit.parameterTree?.parameter(withAddress: 0)?.value = AUValue(max(0, min(1, (c + 12) / 12))) }
        // mixer → master effects → limiter → output
        let fmt = engine.mainMixerNode.outputFormat(forBus: 0)
        engine.attach(limiter)
        engine.disconnectNodeOutput(engine.mainMixerNode)
        masterFx = makeSlots(doc.master_effects)
        var last: AVAudioNode = engine.mainMixerNode
        for f in masterFx {
            engine.attach(f.node)
            engine.connect(last, to: f.node, format: fmt)
            last = f.node
        }
        engine.connect(last, to: limiter, format: fmt)
        engine.connect(limiter, to: engine.outputNode, format: fmt)
        return chains.count + pending.count
    }

    /// Schedules the segments. Each player’s time counts seconds of audio consumed:
    /// before the track enters, it runs at its entry rate (held fixed until
    /// then); afterwards, segments run consecutively.
    func schedule(from: Double) { for c in chains { scheduleChain(c, from: from) } }

    private func scheduleChain(_ c: Chain, from: Double) {
        do {
            let sr = c.file.processingFormat.sampleRate
            let item = c.item
            let segs = item.segments.sorted { $0.mixStart < $1.mixStart }
            guard let first = segs.first else { return }
            let started = from >= item.mixStart
            let accNow = started ? item.toSource(from) : first.acc
            let idle = started ? 0 : (item.mixStart - from) * (c.pitch == nil ? 1 : item.rate(at: item.mixStart))
            c.pitch?.rate = Float(max(1.0 / 32, min(32, item.rate(at: max(from, item.mixStart)))))
            c.sync.from = from; c.sync.idle = idle; c.sync.accNow = accNow
            c.sync.idleRate = c.pitch == nil ? 1 : item.rate(at: item.mixStart)
            c.sync.consumed = 0; c.sync.lastMix = .nan
            c.sync.lastRate = Double(c.pitch?.rate ?? 1)
            c.sync.hop = 4096 / Double(max(1, c.pitch?.overlap ?? 16))
            for seg in segs where seg.mixEnd > from {
                var startSrc = seg.srcStart
                var playerTime = idle + (seg.acc - accNow)
                if started, from > seg.mixStart {           // the segment is already halfway through
                    startSrc = seg.srcStart + (accNow - seg.acc)
                    playerTime = 0
                }
                // Playlist positions → file samples according to AVAudioFile (c.lead); if they fall
                // before its start (the silence frame the original does count), wait.
                var a = AVAudioFramePosition(max(0, startSrc) * sr) - c.lead
                var at = max(0, playerTime)
                if a < 0 { at += Double(-a) / sr; a = 0 }
                let e = min(c.file.length, AVAudioFramePosition(seg.srcEnd * sr) - c.lead)
                guard e > a else { continue }
                let when = AVAudioTime(sampleTime: AVAudioFramePosition(at * sr), atRate: sr)
                c.player.scheduleSegment(c.file, startingFrame: a, frameCount: AVAudioFrameCount(e - a), at: when)
            }
        }
    }

    func start(at time: AVAudioTime?) { for c in chains { c.player.play(at: time) } }

    func teardown() {
        pending.removeAll()
        for c in chains {
            c.player.stop()
            for n in [c.player, c.pitch, c.eq, c.gain].compactMap({ $0 as AVAudioNode? }) { engine.disconnectNodeOutput(n); engine.detach(n) }
            for f in c.fx { engine.disconnectNodeOutput(f.node); engine.detach(f.node); f.node.reset() }
        }
        chains.removeAll()
        for f in masterFx { engine.disconnectNodeOutput(f.node); engine.detach(f.node); f.node.reset() }
        masterFx.removeAll()
        if limiter.engine != nil {
            let fmt = engine.mainMixerNode.outputFormat(forBus: 0)
            engine.disconnectNodeOutput(limiter)
            engine.disconnectNodeOutput(engine.mainMixerNode)
            engine.detach(limiter)
            engine.connect(engine.mainMixerNode, to: engine.outputNode, format: fmt)
        }
    }

    /// Tempo-change quality (AUNewTimePitch, 3…32): more overlap = fewer artifacts.
    static var timePitchOverlap: Float = {
        let a = CommandLine.arguments
        if let i = a.firstIndex(of: "--overlap"), i + 1 < a.count, let v = Float(a[i + 1]) { return v }
        return Float(UserDefaults.standard.object(forKey: "MM8 TimePitch Overlap") as? Double ?? 16)
    }()
    /// For tests: send every track through the tempo changer (as before).
    static var forceTimePitch = CommandLine.arguments.contains("--forcepitch")

    private static func value(_ env: [(t: Double, db: Double)], at t: Double) -> Double? {
        guard let first = env.first else { return nil }
        if t <= first.t { return first.db }
        for i in 1..<env.count where t < env[i].t {
            let a = env[i - 1], b = env[i]
            return a.db + (b.db - a.db) * (t - a.t) / max(1e-9, b.t - a.t)
        }
        return env.last!.db
    }

    /// Volume, EQ and tempo at mix instant `mix`.
    func update(at mix: Double) {
        for c in chains {
            let item = c.item
            if let p = c.pitch, mix <= item.mixEnd + 0.5 {
                let ideal = mix >= item.mixStart ? item.rate(at: mix) : c.sync.idleRate
                var r = ideal
                if Self.servo {
                    let s = c.sync
                    // What it has consumed since the previous block (at the real rate of then).
                    if !s.lastMix.isNaN, mix > s.lastMix { s.consumed += Self.effectiveRate(s.lastRate, hop: s.hop) * (mix - s.lastMix) }
                    s.lastMix = mix
                    let err = expected(c, at: mix) - s.consumed           // > 0: running behind
                    let want = ideal + max(-0.02, min(0.02, err / 0.2)) * ideal
                    // An exact whole hop is requested (so the model matches what the AU does), and
                    // never exactly 1.0: there AUNewTimePitch changes mode and its delay jumps
                    // (measured: at 1.00013 drift went from 41 to 88 ms in 5 minutes).
                    var q = (want * s.hop).rounded()
                    if q == s.hop { q = err >= 0 ? s.hop + 1 : s.hop - 1 }
                    r = q / s.hop
                    s.lastRate = r
                }
                let fr = Float(max(1.0 / 32, min(32, r)))
                if p.rate != fr { p.rate = fr }          // changing it is costly: only if it changes
            }
            // Before the track enters and after it ends there is nothing more to adjust.
            if mix < item.mixStart - 0.5 || mix > item.mixEnd + 0.5 { continue }
            let seg = item.segments.first { mix >= $0.mixStart && mix < $0.mixEnd } ?? item.segments[0]
            let src = seg.source(item, at: mix)
            let db = Self.value(c.volume, at: src) ?? 0
            let lin = db <= -49.5 ? 0 : pow(10, db / 20)
            let gv = AUValue(min(1, lin / 4))
            if let gp = c.gainParam, gp.value != gv { gp.value = gv }
            if let eq = c.eq {
                eq.bands[0].gain = Float(max(-60, min(24, Self.value(c.bass, at: src) ?? 0)))
                eq.bands[1].gain = Float(max(-60, min(24, Self.value(c.mid, at: src) ?? 0)))
                eq.bands[2].gain = Float(max(-60, min(24, Self.value(c.treble, at: src) ?? 0)))
            }
            // Effect automation (Effects Parameter Markers)
            for f in c.fx where !f.auto.isEmpty {
                for a in f.auto {
                    guard let v = Self.value(a.env, at: src) else { continue }
                    if a.param == 0xFFF {
                        if f.node.bypass != (v < 0.5) {
                            f.node.bypass = v < 0.5
                            if Self.logFx { Log.write(String(format: "effect %@ %@ at %.2f s (audio %.2f s); bypass read %d", f.type.name, v < 0.5 ? "off" : "on", mix, src, f.node.auAudioUnit.shouldBypassEffect ? 1 : 0)) }
                        }
                        continue
                    }
                    if !f.resolved.native {
                        // AIR automation: to the equivalent parameter of the built-in effect.
                        if let (k, conv) = f.airMap?[a.param], k < f.type.params.count { FxHost.set(f.type, f.type.params[k], conv(v), on: f.node) }
                        continue
                    }
                    guard a.param < f.type.params.count else { continue }
                    FxHost.set(f.type, f.type.params[a.param], v, on: f.node)
                }
            }
        }
    }

    /// Effect changes without remounting the graph (when moving a knob while playing).
    func applyEffects(_ d: PLDocument) {
        doc = d
        for c in chains where c.index < d.tracks.count {
            let t = d.tracks[c.index]
            for f in c.fx { if let e = t.effects.first(where: { $0.slot == f.slot }) { FxHost.apply(e, f.resolved, to: f.node) } }
            Self.automation(t, c.fx)
        }
        for f in masterFx { if let e = d.master_effects.first(where: { $0.slot == f.slot }) { FxHost.apply(e, f.resolved, to: f.node) } }
    }
    /// Does the graph have the same effects (instances and order) as the playlist?
    func sameEffects(as d: PLDocument) -> Bool {
        guard masterFx.map(\.slot) == d.master_effects.map(\.slot) else { return false }
        for c in chains where c.index < d.tracks.count {
            if c.fx.map(\.slot) != d.tracks[c.index].effects.map(\.slot) { return false }
        }
        return true
    }
}

/// Live playback.
final class Player {
    static let shared = Player()

    private let engine = AVAudioEngine()
    private var graph: MixGraph?
    private var startHost: UInt64 = 0
    private var startMix: Double = 0
    private var timer: Timer?
    private(set) var isPlaying = false
    private var pausedAt: Double = 0
    var peakL: Float = 0, peakR: Float = 0
    private var preview: AVAudioPlayer?

    /// Current position in the mix (s).
    var position: Double {
        guard isPlaying else { return pausedAt }
        let now = mach_absolute_time()
        guard now > startHost else { return startMix }      // starts a few ms in the future
        return startMix + Double(now - startHost) * Self.ticksToSeconds
    }
    private static let ticksToSeconds: Double = {
        var tb = mach_timebase_info_data_t()
        mach_timebase_info(&tb)
        return Double(tb.numer) / Double(tb.denom) / 1e9
    }()

    init() {
        let mixer = engine.mainMixerNode
        mixer.installTap(onBus: 0, bufferSize: 1024, format: mixer.outputFormat(forBus: 0)) { [weak self] buf, _ in
            guard let self, let ch = buf.floatChannelData else { return }
            let n = Int(buf.frameLength)
            var l: Float = 0, r: Float = 0
            for i in 0..<n { l = max(l, abs(ch[0][i])) }
            if buf.format.channelCount > 1 { for i in 0..<n { r = max(r, abs(ch[1][i])) } } else { r = l }
            self.peakL = max(l, self.peakL * 0.85)
            self.peakR = max(r, self.peakR * 0.85)
            // Live loudness (EBU R128, short-term) for the LUFS meter.
            self.loudLock.lock()
            if self.loud == nil { self.loud = mmn_loud_new(buf.format.sampleRate, Int32(buf.format.channelCount)) }
            mmn_loud_add(self.loud, ch[0], buf.format.channelCount > 1 ? ch[1] : nil, Int32(n))
            self.loudLock.unlock()
        }
        setDevice()
        // Stability: if the output device changes (unplugged, sample rate change…),
        // AVAudioEngine stops; it is remounted and playback continues from where it was.
        NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main) { [weak self] _ in
            guard let self else { return }
            Log.write("audio configuration change (output \(self.outputName))")
            if self.isPlaying { let at = self.position; self.play(from: at) }
        }
    }

    // MARK: Output (Tools › Audio Output Configuration)

    func applyOutputDevice() {
        let wasPlaying = isPlaying, at = position
        if wasPlaying { stopNodes() }
        engine.stop()
        setDevice()
        if wasPlaying { play(from: at) }
    }
    private func setDevice() {
        guard let dev = OutputConfig.main(), let au = engine.outputNode.audioUnit else { return }
        var id = dev.id
        AudioUnitSetProperty(au, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, &id, UInt32(MemoryLayout<AudioDeviceID>.size))
    }
    var outputName: String { OutputConfig.main()?.name ?? "—" }

    // MARK: Transport

    func toggle(from t: Double? = nil) { isPlaying ? pause() : play(from: t ?? pausedAt) }

    /// Live, mount only tracks near the cursor (--nolazy: all of them, as before).
    static var lazy = !CommandLine.arguments.contains("--nolazy")
    var chainCount: Int { graph?.chainCount ?? 0 }

    // MARK: Loudness meter

    private let loudLock = NSLock()
    private var loud: OpaquePointer?
    /// Short-term loudness (3 s) of what is playing, in LUFS (−inf if nothing is playing).
    var shortTermLUFS: Double {
        loudLock.lock(); defer { loudLock.unlock() }
        return loud.map { mmn_loud_shortterm($0) } ?? -.infinity
    }
    private func resetLoudness() {
        loudLock.lock(); if let l = loud { mmn_loud_free(l) }; loud = nil; loudLock.unlock()
    }

    // MARK: Record the session (Playback › Record Mix…)

    /// Records what leaves the main output (after the limiter) while it plays, even if
    /// playback stops, the cursor moves, or the playlist changes: everything goes sequentially to the same file.
    private(set) var recordURL: URL?
    private var recordFile: AVAudioFile?
    private let recordLock = NSLock()
    private(set) var recordedFrames: AVAudioFramePosition = 0
    private var tapped: AVAudioNode?
    var isRecording: Bool { recordURL != nil }
    private var recordRate = 44100.0
    var recordedSeconds: Double { Double(recordedFrames) / recordRate }

    func startRecording(to url: URL) {
        recordURL = url
        recordedFrames = 0
        recordFile = nil
        if let g = graph { installRecordTap(g) }
        Log.write("recording: \(url.path)")
        NotificationCenter.default.post(name: .playerState, object: nil)
    }
    func stopRecording() {
        removeRecordTap()
        recordLock.lock(); recordFile = nil; recordLock.unlock()
        Log.write(String(format: "recording finished: %.1f s", recordedSeconds))
        recordURL = nil
        NotificationCenter.default.post(name: .playerState, object: nil)
    }
    private func installRecordTap(_ g: MixGraph) {
        guard let url = recordURL else { return }
        let node = g.outputTapNode
        let fmt = node.outputFormat(forBus: 0)
        recordRate = fmt.sampleRate
        recordLock.lock()
        if recordFile == nil {
            let settings: [String: Any] = [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: fmt.sampleRate, AVNumberOfChannelsKey: fmt.channelCount,
                                           AVLinearPCMBitDepthKey: 24, AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsFloatKey: false]
            recordFile = try? AVAudioFile(forWriting: url, settings: settings, commonFormat: .pcmFormatFloat32, interleaved: false)
        }
        recordLock.unlock()
        node.installTap(onBus: 0, bufferSize: 4096, format: fmt) { [weak self] buf, _ in
            guard let self else { return }
            self.recordLock.lock(); defer { self.recordLock.unlock() }
            guard let f = self.recordFile, f.processingFormat.sampleRate == buf.format.sampleRate else { return }
            try? f.write(from: buf)
            self.recordedFrames += AVAudioFramePosition(buf.frameLength)
        }
        tapped = node
    }
    private func removeRecordTap() { tapped?.removeTap(onBus: 0); tapped = nil }

    func play(from t: Double) {
        stopNodes()
        let s = Session.shared
        let from = max(0, min(t, max(0, s.layout.total - 0.05)))
        let g = MixGraph(engine: engine, layout: s.layout, doc: s.doc) { e, t in FxPool.shared.node(for: e, type: t) }
        let n = g.build(from: from, audioPath: { s.audioPath($0) }, horizon: Self.lazy ? 30 : nil)
        Log.write("play from \(String(format: "%.2f", from)) s: \(n) tracks with audio of \(s.layout.items.count)")
        guard n > 0 else { pausedAt = from; return }
        setDevice()
        engine.prepare()
        do { try engine.start() } catch { Log.write("ERROR starting audio: \(error)"); g.teardown(); return }
        g.schedule(from: from)
        g.update(at: from)
        let host = mach_absolute_time() + UInt64(0.08 / Self.ticksToSeconds)
        g.start(at: AVAudioTime(hostTime: host))
        resetLoudness()
        if isRecording { installRecordTap(g) }
        graph = g
        startHost = host
        startMix = from
        isPlaying = true
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(timer!, forMode: .common)
        Log.write("playing · output \(outputName)")
        NotificationCenter.default.post(name: .playerState, object: nil)
    }

    func pause() {
        Log.write("pause at \(String(format: "%.2f", position))")
        pausedAt = position
        stopNodes()
        NotificationCenter.default.post(name: .playerState, object: nil)
        NotificationCenter.default.post(name: .playerTick, object: nil)
    }

    func stop() {
        Log.write("stop")
        stopNodes()
        pausedAt = 0
        NotificationCenter.default.post(name: .playerState, object: nil)
        NotificationCenter.default.post(name: .playerTick, object: nil)
    }

    func seek(_ t: Double) {
        if isPlaying { play(from: t) } else { pausedAt = max(0, t); NotificationCenter.default.post(name: .playerTick, object: nil) }
    }

    private func stopNodes() {
        removeRecordTap()
        timer?.invalidate(); timer = nil
        // The engine always stops (and before tearing down the graph): while the engine is running
        // the limiter cannot be disconnected, and newly connected players do not start.
        engine.stop()
        graph?.teardown(); graph = nil
        engine.reset()
        isPlaying = false
        peakL = 0; peakR = 0
    }

    /// Effects changed: applied at once; if which effects exist changed, remount.
    func effectsChanged() {
        guard isPlaying, let g = graph else { return }
        if g.sameEffects(as: Session.shared.doc) { g.applyEffects(Session.shared.doc) } else { play(from: position) }
    }

    private func tick() {
        let p = position
        if p >= Session.shared.layout.total + 0.5 { Log.write("end of mix"); stop(); return }
        graph?.update(at: p)
        if Self.lazy {
            graph?.extend(at: p) {
                let host = mach_absolute_time() + UInt64(0.05 / Self.ticksToSeconds)
                return (self.startMix + Double(host - self.startHost) * Self.ticksToSeconds, AVAudioTime(hostTime: host))
            }
        }
        NotificationCenter.default.post(name: .playerTick, object: nil)
    }

    // MARK: Library preview

    func previewPlay(path: String) {
        preview?.stop()
        preview = try? AVAudioPlayer(contentsOf: URL(fileURLWithPath: path))
        preview?.play()
    }
    func previewStop() { preview?.stop(); preview = nil }
    var isPreviewing: Bool { preview?.isPlaying ?? false }
}

import Foundation

/// Where each track falls in the mix and at what tempo it plays at each instant.
///
/// MixMeister rules (docs/spec/mmp.md, transitions.xml, and checks with Spinning310):
/// · A track’s intro anchor falls on the previous track’s outro anchor, whatever the
///   transition (the transition decides where anchors and volumes go when applied).
/// · A track’s own tempo: its original-tempo marker (what the BPM column shows).
/// · With no tempo markers, the track plays at its own tempo ("Automatic").
/// · Tempo markers from every track form the mix tempo curve, with linear ramps
///   between one and the next even when they sit on different tracks; a track with markers
///   follows that curve for its whole duration. That is how 131.7 and 130.5 appear on rows 13 and 14 of
///   Spinning310, which are on no marker.
/// · Overlays: by mix measure, at the mix tempo (Beat sync with Master Tempo).
struct MixLayout {
    struct Seg {
        var mixStart: Double; var mixEnd: Double; var srcStart: Double; var srcEnd: Double; var reversed: Bool
        /// Value of Item.toSource at the start of the segment (on main tracks = srcStart; on
        /// overlays, accumulated audio). Real audio at t: srcStart + (toSource(t) − acc).
        var acc: Double
        func source(_ item: Item, at mix: Double) -> Double {
            let s = srcStart + (item.toSource(mix) - acc)
            return reversed ? srcEnd - (s - srcStart) : s
        }
    }

    struct Item {
        var index: Int
        var strip: Int
        var overlay: Bool
        var own: Double                 // own tempo (BPM)
        var segments: [Seg] = []
        // Mix ↔ audio mapping, sampled every `dt` s of mix from t0.
        var t0: Double = 0
        var dt: Double = 0.1
        var src: [Double] = []          // audio seconds at t0 + k·dt
        var tempoCurve: (Double) -> Double = { _ in 120 }

        var mixStart: Double { segments.map(\.mixStart).min() ?? t0 }
        var mixEnd: Double { segments.map(\.mixEnd).max() ?? t0 }
        func tempo(at mix: Double) -> Double { tempoCurve(mix) }
        func rate(at mix: Double) -> Double { own > 0 ? tempo(at: mix) / own : 1 }
        /// Tempo at entry (intro anchor): what the playlist BPM column shows.
        var tempo: Double = 120
        var rate: Double { rate(at: mixStart) }

        func toSource(_ mix: Double) -> Double {
            guard src.count > 1 else { return mix - t0 }
            let x = (mix - t0) / dt
            if x <= 0 { return src[0] + x * dt * rate(at: t0) }
            let k = Int(x)
            if k >= src.count - 1 { return src[src.count - 1] + (x - Double(src.count - 1)) * dt * rate(at: mix) }
            let u = x - Double(k)
            return src[k] + (src[k + 1] - src[k]) * u
        }
        func toMix(_ s: Double) -> Double {
            guard src.count > 1 else { return t0 + s }
            if s <= src[0] { return t0 - (src[0] - s) / max(1e-6, rate(at: t0)) }
            if s >= src[src.count - 1] { return t0 + Double(src.count - 1) * dt + (s - src[src.count - 1]) / max(1e-6, rate(at: t0 + Double(src.count - 1) * dt)) }
            var lo = 0, hi = src.count - 1
            while hi - lo > 1 { let m = (lo + hi) / 2; if src[m] <= s { lo = m } else { hi = m } }
            let u = (s - src[lo]) / max(1e-12, src[hi] - src[lo])
            return t0 + (Double(lo) + u) * dt
        }
    }

    var items: [Item]
    var total: Double
    var masterBPM: Double
    var barOrigin: Double                       // mix instant of measure 0
    var tempoPoints: [(mix: Double, bpm: Double, track: Int, original: Bool)] = []

    static let empty = MixLayout(items: [], total: 0, masterBPM: 0, barOrigin: 0)
    init(items: [Item], total: Double, masterBPM: Double, barOrigin: Double) {
        self.items = items; self.total = total; self.masterBPM = masterBPM; self.barOrigin = barOrigin
    }

    /// Tempo a track plays at with no tempo markers: its original-tempo marker (what
    /// the BPM column shows) or, if it has none, the tempo of its audio.
    static func ownTempo(_ t: PLTrack) -> Double {
        t.markers(MarkerKind.originalTempo).first?.value ?? audioTempo(t)
    }
    /// Real audio tempo (TRKH; the Song Slicer original BPM). Playback rate is
    /// mix tempo / audio tempo. Checked in MixMeister 7.8: Spinning310, track 2,
    /// audio at 101.96 with original-tempo marker 100 plays at 98% (when the audio is set to 50 BPM
    /// in the Song Slicer, the track shortens and the mix goes from 47:34 to 47:30).
    static func audioTempo(_ t: PLTrack) -> Double {
        t.bpm > 0 ? t.bpm : (t.original_bpm ?? (t.bar_us > 0 ? 240e6 / Double(t.bar_us) : 120))
    }

    /// Mix tempo curve: linear interpolation between points (mix, BPM).
    static func curve(_ pts: [(Double, Double)]) -> (Double) -> Double {
        let p = pts.sorted { $0.0 < $1.0 }
        return { t in
            guard let f = p.first else { return 120 }
            if t <= f.0 { return f.1 }
            for i in 1..<p.count where t < p[i].0 {
                let a = p[i - 1], b = p[i]
                return a.1 + (b.1 - a.1) * (t - a.0) / max(1e-9, b.0 - a.0)
            }
            return p.last!.1
        }
    }

    init(doc: PLDocument, strips: Int) {
        // Solved by approximation: tempo markers are in audio time and their
        // mix instant depends on earlier tempos. Three passes are enough (change < 1 ms).
        var points: [(Double, Double)] = []
        var lay = MixLayout.pass(doc: doc, strips: strips, points: points)
        for _ in 0..<3 {
            let tps = lay.tempoPoints.filter { !$0.original }
            points = tps.map { ($0.mix, $0.bpm) }
            var owners: [Int: [Double]] = [:]
            for p in tps { owners[p.track, default: []].append(p.mix) }
            lay = MixLayout.pass(doc: doc, strips: strips, points: points, owners: owners)
        }
        self = lay
    }

    private static func pass(doc: PLDocument, strips: Int, points: [(Double, Double)], owners: [Int: [Double]] = [:]) -> MixLayout {
        let tp0 = owners
        let us = 1e-6
        let global = curve(points)
        var out: [Item] = []
        var prevOutro: Double? = nil
        var firstIntro: Double? = nil
        var master = 0.0
        var tp: [(mix: Double, bpm: Double, track: Int, original: Bool)] = []

        for (i, t) in doc.tracks.enumerated() where !t.overlay {
            let segs = t.segments.sorted { $0.src_start_us < $1.src_start_us }
            let own = audioTempo(t)
            let base = ownTempo(t)
            let marks = t.markers(MarkerKind.tempo)
            let srcStart = Double(segs.first?.src_start_us ?? 0) * us
            let srcEnd = Double(segs.map(\.src_end_us).max() ?? (t.length_us ?? 0)) * us
            let intro = Double(t.markers(MarkerKind.introAnchor).first?.pos_us ?? Int64(srcStart / us)) * us
            let outro = Double(t.markers(MarkerKind.outroAnchor).first?.pos_us ?? Int64(srcEnd / us)) * us
            var item = Item(index: i, strip: i % strips, overlay: false, own: own)
            // No markers: own tempo; with markers: the mix curve (or, on the first
            // pass, the first marker).
            // No markers: own tempo. With markers: ramps between ITS markers (before the
            // first, the first marker’s value). Checked with Spinning310: 19 of 21 rows match the
            // original. Still to observe in MixMeister: tempo drag in beatmix transitions
            // (rows 13 and 21).
            if marks.isEmpty { item.tempoCurve = { _ in base } }
            else if points.isEmpty { let v = marks[0].value; item.tempoCurve = { _ in v } }
            else {
                let mine = points.filter { p in tp0[i]?.contains { abs($0 - p.0) < 1e-6 } ?? false }
                item.tempoCurve = mine.isEmpty ? global : curve(mine)
            }

            let first = prevOutro == nil
            let introMix = prevOutro ?? 0
            // Integrate tempo from the intro anchor, forward and backward.
            let dt = 0.1
            var fwd: [Double] = [intro]
            var tt = introMix, s = intro
            while s < srcEnd + 1 { s += item.rate(at: tt + dt / 2) * dt; tt += dt; fwd.append(s) }
            var back: [Double] = []
            tt = introMix; s = intro
            while s > srcStart - 1 { s -= item.rate(at: tt - dt / 2) * dt; tt -= dt; back.append(s) }
            item.t0 = introMix - Double(back.count) * dt
            item.dt = dt
            item.src = back.reversed() + fwd
            if first {
                // The first track starts at 0: shift everything so its start lands on 0.
                let startMix = item.toMix(srcStart)
                item.t0 -= startMix
            }
            let anchorMix = item.toMix(intro)
            if firstIntro == nil { firstIntro = anchorMix }
            for sg in segs {
                let a = Double(sg.src_start_us) * us, b = Double(sg.src_end_us) * us
                item.segments.append(Seg(mixStart: item.toMix(a), mixEnd: item.toMix(b), srcStart: a, srcEnd: b, reversed: sg.reversed, acc: a))
            }
            if item.segments.isEmpty, srcEnd > 0 {
                item.segments = [Seg(mixStart: item.toMix(0), mixEnd: item.toMix(srcEnd), srcStart: 0, srcEnd: srcEnd, reversed: false, acc: 0)]
            }
            item.tempo = item.tempo(at: (item.mixStart + item.mixEnd) / 2)
            if master == 0 { master = item.tempo }
            for m in marks { tp.append((item.toMix(Double(m.pos_us) * us), m.value, i, false)) }
            for m in t.markers(MarkerKind.originalTempo) { tp.append((item.toMix(Double(m.pos_us) * us), m.value, i, true)) }
            prevOutro = item.toMix(outro)
            out.append(item)
        }

        // Overlays: mix measure + fraction, at the mix tempo; consecutive segments.
        let origin = firstIntro ?? 0
        let masterCurve: (Double) -> Double = points.isEmpty ? { _ in master > 0 ? master : 120 } : global
        for (i, t) in doc.tracks.enumerated() where t.overlay {
            let segs = t.segments
            let own = audioTempo(t)
            var item = Item(index: i, strip: i % strips, overlay: true, own: own)
            item.tempoCurve = masterCurve
            let bar = 240 / max(1, masterCurve(origin))
            let f = segs.first
            let at = origin + (Double(f?.overlay_measure ?? 0) + (f?.overlay_fraction ?? 0)) * bar
            let srcStart = Double(f?.src_start_us ?? 0) * us
            let total = segs.reduce(0.0) { $0 + Double($1.src_end_us - $1.src_start_us) * us }
            let dt = 0.1
            var arr: [Double] = [0]
            var tt = at, s = 0.0
            while s < total + 1 { s += item.rate(at: tt + dt / 2) * dt; tt += dt; arr.append(s) }
            item.t0 = at; item.dt = dt; item.src = arr          // here “src” = accumulated overlay audio
            var acc = 0.0
            for sg in segs {
                let len = Double(sg.src_end_us - sg.src_start_us) * us
                item.segments.append(Seg(mixStart: item.toMix(acc), mixEnd: item.toMix(acc + len),
                                         srcStart: Double(sg.src_start_us) * us, srcEnd: Double(sg.src_end_us) * us, reversed: sg.reversed, acc: acc))
                acc += len
            }
            _ = srcStart
            item.tempo = masterCurve(at)
            out.append(item)
        }
        out.sort { $0.index < $1.index }
        var lay = MixLayout(items: out, total: out.map(\.mixEnd).max() ?? 0, masterBPM: master, barOrigin: origin)
        lay.tempoPoints = tp.sorted { $0.mix < $1.mix }
        return lay
    }

    /// Main track playing at an instant (the last one that has started).
    func primary(at t: Double) -> Item? { items.last { !$0.overlay && $0.mixStart <= t } ?? items.first { !$0.overlay } }
    func tempo(at t: Double) -> Double { primary(at: t)?.tempo(at: t) ?? masterBPM }
}

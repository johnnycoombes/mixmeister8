import Foundation
import SQLite3

/// A library track (a ZCATALOG row in the MixMeister catalog).
struct LibraryItem: Hashable {
    var id: Int
    var path: String
    var fileID: String          // ZMUSICFILEID without hyphens, uppercase: = TRKH+8 of playlists
    var title: String
    var artist: String
    var album: String
    var genre: String
    var composer: String
    var label: String
    var comments: String
    var year: String
    var user1: String
    var user2: String
    var trackNumber: Int
    var rating: Int
    var bpm: Double
    var keyNote: Int?           // 0 = C … 11 = B
    var minor: Bool
    var seconds: Double
    var bitrate: Int
    var dateAdded: Date?
    var categories: [String] = []
    var tweaked: Bool

    static let noteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]
    var keyText: String {
        guard let k = keyNote else { return "" }
        return Self.noteNames[k] + (minor ? (Self.noteNames[k].count == 1 ? " m" : "m") : "")
    }
    /// KEYCODE number as MixMeister shows it: position on the circle of fifths starting at
    /// A minor = 1 (A m ①, E m ②, B m ③ … C m ⑩); for majors, C = 1. Checked against the
    /// KEYCODE column of a real library.
    var keyCodeNumber: Int? {
        guard let k = keyNote else { return nil }
        let base = minor ? 9 : 0
        return (((k - base) * 7) % 12 + 12) % 12 + 1
    }
    var keyCode: String {
        guard let n = keyCodeNumber else { return "" }
        return String(UnicodeScalar(UInt32(0x2460 + n - 1))!)   // ① … ⑫
    }
    var timeText: String { seconds > 0 ? String(format: "%d:%02d", Int(seconds) / 60, Int(seconds) % 60) : "" }
}

struct CatalogTweak { var name: String; var data: Data; var isDefault: Bool }

/// Reads the MixMeister library (Core Data over SQLite) without touching it: it is copied with the
/// SQLite backup API (including pending WAL) and the copy is read.
final class Catalog {
    private(set) var items: [LibraryItem] = []
    private(set) var categories: [String] = []
    private(set) var sourcePath: String?
    /// Tweaks saved in MixMeister 7.8, by audio identifier (read-only; MixMeister 8
    /// copies them to its own store the first time, see Tweaks.swift).
    private(set) var tweaks: [String: [CatalogTweak]] = [:]

    static var candidates: [String] {
        let base = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/MixMeister Technology")
        return ["MixMeister Engine 7", "MixMeister Engine Studio 7", "MixMeister Engine Express 7"].map {
            base.appendingPathComponent($0).appendingPathComponent("catalog.mdb").path
        }
    }

    static func findMixMeisterCatalog() -> String? {
        candidates.first { FileManager.default.fileExists(atPath: $0) }
    }

    func load(from path: String) throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("mm8-catalog-\(UUID().uuidString).sqlite").path
        defer { for x in ["", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: tmp + x) } }
        try Self.snapshot(path, to: tmp)
        var db: OpaquePointer?
        guard sqlite3_open_v2(tmp, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK else { throw EngineError.message("cannot open the catalog") }
        defer { sqlite3_close(db) }

        var cats: [Int: String] = [:]
        try query(db, "SELECT Z_PK, ZCATEGORYNAME FROM ZCATEGORY ORDER BY ZCATEGORYNAME") { st in
            cats[Int(sqlite3_column_int64(st, 0))] = text(st, 1)
        }
        var links: [Int: [String]] = [:]
        try? query(db, "SELECT Z_1CATALOG1, Z_2CATEGORY FROM Z_1CATEGORY") { st in
            if let c = cats[Int(sqlite3_column_int64(st, 1))] { links[Int(sqlite3_column_int64(st, 0)), default: []].append(c) }
        }
        var out: [LibraryItem] = []
        let sql = """
            SELECT Z_PK, ZFILENAME, ZMUSICFILEID, ZSONGTITLE, ZARTISTNAME, ZALBUMNAME, ZGENRE, ZCOMPOSER, ZLABEL,
                   ZCOMMENTS, ZYEAR, ZUSER1, ZUSER2, ZTRACKNUMBER, ZRATING, ZBPM, ZKEY, ZKEYFLAGS, ZSAMPLECOUNT,
                   ZSAMPLERATE, ZBITRATE, ZDATEADDED, ZDEFAULTTRACKPRESET FROM ZCATALOG
            """
        try query(db, sql) { st in
            let pk = Int(sqlite3_column_int64(st, 0))
            let keyFlags = sqlite3_column_int(st, 17)
            let sr = Double(sqlite3_column_int(st, 19))
            let added = sqlite3_column_double(st, 21)
            out.append(LibraryItem(
                id: pk, path: text(st, 1),
                fileID: text(st, 2).replacingOccurrences(of: "-", with: "").uppercased(),
                title: text(st, 3), artist: text(st, 4), album: text(st, 5), genre: text(st, 6), composer: text(st, 7),
                label: text(st, 8), comments: text(st, 9), year: text(st, 10), user1: text(st, 11), user2: text(st, 12),
                trackNumber: Int(sqlite3_column_int(st, 13)), rating: Int(sqlite3_column_int(st, 14)),
                bpm: sqlite3_column_double(st, 15),
                keyNote: keyFlags & 1 != 0 ? Int(sqlite3_column_int(st, 16)) % 12 : nil,
                minor: keyFlags & 1 != 0,   // see docs/spec/catalog.md: detected keys are shown as minor
                seconds: sr > 0 ? Double(sqlite3_column_int64(st, 18)) / sr : 0,
                bitrate: Int(sqlite3_column_int(st, 20)),
                dateAdded: added > 0 ? Date(timeIntervalSinceReferenceDate: added) : nil,
                categories: links[pk] ?? [],
                tweaked: sqlite3_column_type(st, 22) != SQLITE_NULL))
        }
        // Tweaks (ZTRACKPRESET): MMDM block per song; ZDEFAULTTRACKPRESET marks the default one.
        var tw: [String: [CatalogTweak]] = [:]
        let byPK = Dictionary(out.map { ($0.id, $0.fileID) }, uniquingKeysWith: { a, _ in a })
        try? query(db, """
            SELECT p.ZCATALOG, p.ZTRACKPRESETNAME, p.ZTRACKPRESETDATA, (c.ZDEFAULTTRACKPRESET = p.Z_PK)
            FROM ZTRACKPRESET p LEFT JOIN ZCATALOG c ON c.Z_PK = p.ZCATALOG
            """) { st in
            guard let fid = byPK[Int(sqlite3_column_int64(st, 0))], let blob = sqlite3_column_blob(st, 2) else { return }
            let data = Data(bytes: blob, count: Int(sqlite3_column_bytes(st, 2)))
            tw[fid, default: []].append(CatalogTweak(name: text(st, 1), data: data, isDefault: sqlite3_column_int(st, 3) == 1))
        }
        tweaks = tw
        catalogItems = out
        rebuildItems()
        categories = cats.values.sorted()
        sourcePath = path
    }

    func item(fileID: String) -> LibraryItem? { items.first { $0.fileID == fileID.uppercased() } }

    // MARK: Songs added with MixMeister 8 (Library8.swift), alongside MixMeister’s

    private var catalogItems: [LibraryItem] = []
    private var extraItems: [LibraryItem] = []
    /// MixMeister 8 songs; ones already in the MixMeister library are not repeated.
    func setExtra(_ e: [LibraryItem]) { extraItems = e; rebuildItems() }
    func hasPath(_ p: String) -> Bool { catalogItems.contains { $0.path == p } }
    private let lock = NSLock()   // the MixMeister library is read in the background
    private func rebuildItems() {
        lock.lock(); defer { lock.unlock() }
        let known = Set(catalogItems.map(\.path))
        items = (catalogItems + extraItems.filter { !known.contains($0.path) })
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    // MARK: SQLite

    /// Copies the database with its WAL and shared-memory index; opening the copy applies the WAL.
    /// The original is never opened (MixMeister may be using it).
    private static func snapshot(_ src: String, to dst: String) throws {
        let fm = FileManager.default
        for suffix in ["", "-wal", "-shm"] where fm.fileExists(atPath: src + suffix) {
            try? fm.removeItem(atPath: dst + suffix)
            try fm.copyItem(atPath: src + suffix, toPath: dst + suffix)
        }
        var db: OpaquePointer?
        guard sqlite3_open(dst, &db) == SQLITE_OK else { throw EngineError.message("cannot open the catalog copy") }
        sqlite3_exec(db, "PRAGMA wal_checkpoint(TRUNCATE)", nil, nil, nil)
        sqlite3_close(db)
    }

    private func query(_ db: OpaquePointer?, _ sql: String, _ row: (OpaquePointer) -> Void) throws {
        var st: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &st, nil) == SQLITE_OK, let st else {
            throw EngineError.message(String(cString: sqlite3_errmsg(db)))
        }
        defer { sqlite3_finalize(st) }
        while sqlite3_step(st) == SQLITE_ROW { row(st) }
    }
}

private func text(_ st: OpaquePointer, _ i: Int32) -> String {
    guard let c = sqlite3_column_text(st, i) else { return "" }
    return String(cString: c)
}

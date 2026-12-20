# Core Data model of the original (MmCatalog.mom)

Decoded with `tools/mom.py`. Types according to NSAttributeType.


### TrackPreset  (class: TrackPresetMO)
- trackPresetData: Binary
- lastUpdated: Date
- smallFingerprint: Binary
- profileWorkItem: -> ProfileWorkItem (to-many)
- syncRequired: Int32
- trackPresetID: Int32 (required)
- trackPresetName: String
- trackPresetGlobalID: String
- catalog: -> Catalog (to-one)

### Category  (class: CategoryMO)
- lastUpdated: Date
- categoryGlobalID: String
- catalog: -> Catalog (to-many)
- categoryName: String
- categoryID: Int32

### Catalog  (class: CatalogItemMO)
- pendingDefaultMixClear: Int32
- profileWorkItem: -> ProfileWorkItem (to-many)
- catalogGlobalID: String
- category: -> Category (to-many)
- beatCount: Int32
- genre: String
- comments: String
- sampleRate: Int32
- label: String
- albumName: String
- year: String
- key: Int32
- keyFlags: Int32
- musicFileID: String
- lastUpdated: Date
- fileType: Int32
- user1: String
- trackNumber: Int32
- songTitle: String
- bpm: Float
- fileName: String
- fileLastWritten: Date
- catalogID: Int32
- artistName: String
- composer: String
- pendingUpdate: Int32
- bitRate: Int32
- sampleCount: Int64
- dateAdded: Date
- trackPreset: -> TrackPreset (to-many)
- user2: String
- thumbNail: Binary
- montagePreset: -> MontagePreset (to-many)
- defaultTrackPreset: -> TrackPreset (to-one)
- rating: Int32

### MontagePreset  (class: $null)
- flags: Int32
- catalog: -> Catalog (to-many)
- transitionLength: Float
- name: String
- styleID: Int32
- transitionID: Int32

### ProfileWorkItem  (class: ProfileWorkItemMO)
- trackPreset: -> TrackPreset (to-one)
- catalog: -> Catalog (to-one)
- workItemID: Int32 (required)
- priority: Int32
- checkoutExpirationDate: Date
- action: String

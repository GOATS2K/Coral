import SwiftUI

/// Favourites' three lists, loaded together under one time limit.
struct FavouriteLists: Sendable {
    let tracks: [Track]
    let albums: [Album]
    let artists: [ArtistListItem]
}

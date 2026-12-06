import { api, get } from '../api/client'
import { artistNamesChanged } from '../state/artistNames'

/** Unmerge (Settings › Done, and the toast's Undo): the server restores the same artist ids and favourites. */
export async function unmerge(mergeId: string) {
  await get(api.DELETE('/api/artists/merges/{mergeId}', { params: { path: { mergeId } } }))
  artistNamesChanged()
}

/** Split again: removes a never-split name; its tracks go back to the separate artists. */
export async function splitAgain(ruleId: string) {
  await get(api.DELETE('/api/artists/no-split/{ruleId}', { params: { path: { ruleId } } }))
  artistNamesChanged()
}

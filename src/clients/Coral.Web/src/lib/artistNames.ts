import { api, get } from '../api/client'
import { artistNamesChanged } from '../state/artistNames'
import { showToast } from '../state/toast'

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

/** Keep apart (Round W19, Undo added 2026-12-06): the suggestion stops showing; Undo brings it back. */
export async function keepApart(id: string, label: string) {
  const { ruleId } = await get(api.POST('/api/artists/duplicates/keep-apart', { body: { id } }))
  artistNamesChanged()
  showToast({ text: `Kept apart: ${label}`, undo: () => { suggestAgain(ruleId).catch((e) => console.warn('[artist names] undo keep apart', e)) } })
}

/** Undoes Keep apart (the toast's Undo and the Done row's Undo): the suggestion returns to its section. */
export async function suggestAgain(ruleId: string) {
  await get(api.DELETE('/api/artists/duplicates/keep-apart/{ruleId}', { params: { path: { ruleId } } }))
  artistNamesChanged()
}

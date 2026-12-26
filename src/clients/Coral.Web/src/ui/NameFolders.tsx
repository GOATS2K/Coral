import * as I from './icons'

/*
 * Tag to filename with folders in the template: the list of new names has a heading for every folder, and a line above
 * it says that the files move.
 */

/** A folder in the list of new names; the files under it are in it afterwards. Empty: the music folder itself. */
export function FolderHeading({ folder }: { folder: string }) {
  return <li className="te-folder"><I.Folder size={16} /><span>{folder || 'Music folder'}</span></li>
}

/** "The files move to this folder, with the cover image." Disc folders (CD1, CD2) share the one image of their album folder. */
// eslint-disable-next-line react-refresh/only-export-components
export function moveLine(files: number, folders: number, images: number) {
  const covers = images === 0 ? '' : images === 1 ? ', with the cover image' : ', with the cover images'
  return `${files === 1 ? 'The file moves' : 'The files move'} to ${folders === 1 ? 'this folder' : 'these folders'}${covers}.`
}

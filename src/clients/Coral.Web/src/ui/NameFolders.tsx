import * as I from './icons'

/*
 * Tag to filename with folders in the template: the list of new names has a heading for every folder, and a line above
 * it says that the files move.
 */

/** A folder in the list of new names; the files under it are in it afterwards. Empty: the music folder itself. */
export function FolderHeading({ folder }: { folder: string }) {
  return <li className="te-folder"><I.Folder size={16} /><span>{folder || 'Music folder'}</span></li>
}

/** "The files move to this folder, with everything else in the old one." `oldFolders`: how many folders go whole. */
// eslint-disable-next-line react-refresh/only-export-components
export function moveLine(files: number, folders: number, oldFolders: number) {
  const rest = oldFolders === 0 ? '' : `, with everything else in the old ${oldFolders === 1 ? 'one' : 'ones'}`
  return `${files === 1 ? 'The file moves' : 'The files move'} to ${folders === 1 ? 'this folder' : 'these folders'}${rest}.`
}

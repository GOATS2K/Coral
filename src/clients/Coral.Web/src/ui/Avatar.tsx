import { useAtomValue } from 'jotai'
import { Link, NavLink } from 'react-router'
import { useServerUpdate } from '../lib/serverVersion'
import { userAtom } from '../state/atoms'
import * as I from './icons'
import { HoverTip } from './Tip'

/** Settings, scrolled to About: it names the new version. */
const updateLink = '/settings#about'

/** The user's initial circle, with a bubble at its top right when there is an update. */
function Initial({ update }: { update: boolean }) {
  const user = useAtomValue(userAtom)
  return (
    <span className={`avatar-box${update ? ' update' : ''}`} aria-hidden="true">
      <span className="avatar">{user?.username[0]?.toUpperCase()}</span>
      {update && <span className="update-bubble"><I.ArrowUp size={10} /></span>}
    </span>
  )
}

/** The full sidebar's initial circle. With an update it is a link to it. */
export function AccountAvatar() {
  const update = useServerUpdate()
  if (!update) return <Initial update={false} />
  return (
    <HoverTip label="Update available" className="avatar-tip">
      <Link to={updateLink} className="avatar-link" aria-label="Update available"><Initial update /></Link>
    </HoverTip>
  )
}

/** The rail's and the narrow Home's initial circle: the link to Settings. The rail's tooltip shows `data-tip`. */
export function SettingsAvatar({ className }: { className: string }) {
  const update = useServerUpdate()
  return (
    <NavLink to={update ? updateLink : '/settings'} className={className} aria-label={update ? 'Settings, update available' : 'Settings'}
      data-tip={update ? 'Update available' : undefined}>
      <Initial update={update} />
    </NavLink>
  )
}

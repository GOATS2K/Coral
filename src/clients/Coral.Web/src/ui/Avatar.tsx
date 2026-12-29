import { useAtomValue } from 'jotai'
import { Link } from 'react-router'
import { serverUpdateAtom, userAtom } from '../state/atoms'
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
  const update = useAtomValue(serverUpdateAtom)
  if (!update) return <Initial update={false} />
  return (
    <HoverTip label="Update available" className="avatar-tip">
      <Link to={updateLink} className="avatar-link" aria-label="Update available"><Initial update /></Link>
    </HoverTip>
  )
}

/** The rail's and the narrow Home's initial circle: the link to Settings. */
export function SettingsAvatar({ tip }: { tip?: boolean }) {
  const update = useAtomValue(serverUpdateAtom)
  return (
    <HoverTip label={tip ? (update ? 'Update available' : 'Settings') : null} className="avatar-tip">
      <Link to={update ? updateLink : '/settings'} className="avatar-link" aria-label={update ? 'Settings, update available' : 'Settings'}>
        <Initial update={update} />
      </Link>
    </HoverTip>
  )
}

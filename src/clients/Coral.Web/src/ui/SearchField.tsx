import { useAtom } from 'jotai'
import { useEffect, useRef } from 'react'
import { NavigationType, useLocation, useNavigate, useNavigationType } from 'react-router'
import { searchTextAtom } from '../state/atoms'
import * as I from './icons'

/** Marks the navigations the field makes while the user types. */
interface Typed { typed: true }
const isTyped = (state: unknown) => (state as Typed | null)?.typed === true

/**
 * The search field of the sidebar and of the Search page. Its text lives in searchTextAtom, so a key is in the field
 * at once. The URL follows the text. React Router renders a new URL in a transition, so it can be a key behind:
 * the field must never take its text back from a URL it wrote itself. Back, Forward and links do set the text.
 */
/** The quick search keys as the hint names them: ⌘K on macOS, Ctrl K elsewhere. */
export const quickSearchKeys = /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent) ? '⌘K' : 'Ctrl K'

export function SearchField({ className, focusIfVisible, hint }: { className?: string, focusIfVisible?: boolean, hint?: boolean }) {
  const [text, setText] = useAtom(searchTextAtom)
  const location = useLocation()
  const navigationType = useNavigationType()
  const navigate = useNavigate()
  const input = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (navigationType !== NavigationType.Pop && isTyped(location.state)) return
    setText(location.pathname === '/search' ? new URLSearchParams(location.search).get('q') ?? '' : '')
    // Only a new location sets the text.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [location.key])

  // Back and Forward also set the text from the browser's URL. The effect above can miss them: after fast typing the
  // router may not have rendered the typed URL yet, so Back lands on the location it still shows and its key is unchanged.
  useEffect(() => {
    const onPop = () => setText(window.location.pathname === '/search' ? new URLSearchParams(window.location.search).get('q') ?? '' : '')
    window.addEventListener('popstate', onPop)
    return () => window.removeEventListener('popstate', onPop)
  }, [setText])

  // The page's field shows only where the sidebar's does not (index.css), so CSS decides which one gets the focus.
  useEffect(() => {
    if (focusIfVisible && input.current?.checkVisibility()) input.current.focus()
  }, [focusIfVisible])

  const search = (q: string) => {
    setText(q)
    // The browser's URL is already up to date while the router's location may still lag, so read it from window.
    const onSearch = window.location.pathname === '/search'
    const params = new URLSearchParams(onSearch ? window.location.search : '')
    if (q) params.set('q', q); else params.delete('q')
    const query = params.toString()
    void navigate(`/search${query ? `?${query}` : ''}`, { replace: onSearch, state: { typed: true } satisfies Typed })
  }

  return (
    <label className={`search-field${className ? ` ${className}` : ''}`}>
      <I.Search />
      <input ref={input} type="search" placeholder="Search" aria-label="Search" value={text}
        onChange={(e) => search(e.target.value)}
        onKeyDown={(e) => e.key === 'Enter' && location.pathname !== '/search' && search(text)} />
      {hint && !text && <kbd className="kbd" aria-hidden="true">{quickSearchKeys}</kbd>}
      {text && <button className="clear" aria-label="Clear search" onClick={() => { search(''); input.current?.focus() }}><I.Close size={12} /></button>}
    </label>
  )
}

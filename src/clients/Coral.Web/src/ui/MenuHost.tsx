import { useAtomValue } from 'jotai'
import { Fragment, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useLocation } from 'react-router'
import { closeMenu, menuAtom, swallowNextClick, type MenuItem } from '../state/menu'
import * as I from './icons'

const MARGIN = 8
const narrow = () => window.innerWidth < 768

type Place = { left: number; top: number }

/** Keeps a panel inside the window: flips above / to the left when it would overflow. */
function fit(want: { x: number; y: number; flipX?: number; flipY?: number }, w: number, h: number): Place {
  let left = want.x
  let top = want.y
  if (left + w > window.innerWidth - MARGIN) left = want.flipX !== undefined ? want.flipX - w : window.innerWidth - MARGIN - w
  if (top + h > window.innerHeight - MARGIN) top = want.flipY !== undefined ? want.flipY - h : window.innerHeight - MARGIN - h
  return { left: Math.max(MARGIN, left), top: Math.max(MARGIN, top) }
}

function items(panel: HTMLElement | null) {
  return panel ? Array.from(panel.querySelectorAll<HTMLButtonElement>(':scope > button[role^="menuitem"]:not([aria-disabled="true"])')) : []
}

function Panel({ label, groups, place, width, onKey, onItemEnter, openIndex, sub, panelRef, onPick }: {
  label: string; groups: MenuItem[][]; place: Place | null; sub?: boolean; width?: number
  onKey: (e: React.KeyboardEvent<HTMLDivElement>) => void
  onItemEnter: (item: MenuItem, index: number, el: HTMLButtonElement) => void
  onPick: (item: MenuItem, index: number, el: HTMLButtonElement) => void
  openIndex: number | null
  panelRef: React.RefObject<HTMLDivElement | null>
}) {
  let n = -1
  return (
    <div ref={panelRef} role="menu" tabIndex={-1} aria-label={label} className={`ctx-menu${sub ? ' sub' : ''}`} onKeyDown={onKey}
      style={{ ...(place ? { left: place.left, top: place.top } : { left: -9999, top: 0, visibility: 'hidden' }), ...(width ? { width } : {}) }}>
      {groups.filter((g) => g.length).map((group, gi) => (
        <Fragment key={gi}>
          {gi > 0 && <div role="separator" className="sep" />}
          {group.map((item) => {
            if (item.header) return <div key={`h${item.label}`} role="presentation" className="hdr">{item.label}</div>
            const i = ++n
            return (
              <button key={i} role={item.checked !== undefined ? 'menuitemradio' : 'menuitem'} aria-checked={item.checked} tabIndex={-1} className={item.destructive ? 'destructive' : undefined}
                aria-disabled={item.disabled || undefined} aria-haspopup={item.submenu ? 'menu' : undefined}
                aria-expanded={item.submenu ? openIndex === i : undefined}
                onPointerEnter={(e) => e.pointerType === 'mouse' && onItemEnter(item, i, e.currentTarget)}
                onClick={(e) => onPick(item, i, e.currentTarget)}>
                {item.icon && <span className="icon">{item.icon}</span>}
                <span className={item.detail ? 'label fit' : 'label'}>{item.label}</span>
                {item.detail && <span className="detail">{item.detail}</span>}
                {item.submenu && <span className="chev"><I.Chevron size={16} /></span>}
              </button>
            )
          })}
        </Fragment>
      ))}
    </div>
  )
}

/**
 * The one context menu: opened by a row's or card's ···, by right-click, or by Shift+F10 / the Menu key.
 * Arrow keys move, Enter picks, → and ← open and close a submenu, Esc closes and returns focus.
 */
export function MenuHost() {
  const open = useAtomValue(menuAtom)
  const location = useLocation()
  const root = useRef<HTMLDivElement>(null)
  const subRef = useRef<HTMLDivElement>(null)
  const [place, setPlace] = useState<{ menu: unknown; at: Place } | null>(null)
  const [sub, setSub] = useState<{ menu: unknown; index: number; item: MenuItem; from: DOMRect; at: Place | null } | null>(null)
  const rootPlace = place?.menu === open ? place.at : null
  const subOpen = sub?.menu === open ? sub : null

  // Close on navigation.
  const path = useRef(location.pathname)
  useEffect(() => {
    if (path.current !== location.pathname) closeMenu()
    path.current = location.pathname
  }, [location.pathname])

  // Place the root menu once it has a size, then focus its first item.
  useLayoutEffect(() => {
    const el = root.current
    if (!open || !el) return
    const w = el.offsetWidth
    const h = el.offsetHeight
    const at = open.anchor
      ? fit({ x: open.anchor.right - w, y: open.anchor.bottom + 4, flipY: open.anchor.top - 4 }, w, h)
      : fit({ x: open.point!.x, y: open.point!.y, flipX: open.point!.x, flipY: open.point!.y }, w, h)
    setPlace({ menu: open, at })
  }, [open])

  // Once placed (and visible), focus the first item for keyboard users, the menu itself otherwise.
  useEffect(() => {
    if (!rootPlace || !open) return
    if (open.keyboard) items(root.current)[0]?.focus({ preventScroll: true })
    else root.current?.focus({ preventScroll: true })
  }, [rootPlace, open])

  // Place a submenu beside its item, first item lined up with it; to the left when there's no room (on top at narrow).
  useLayoutEffect(() => {
    const el = subRef.current
    if (!subOpen || subOpen.at || !el || !root.current) return
    const w = el.offsetWidth
    const h = el.offsetHeight
    const parent = root.current.getBoundingClientRect()
    const at = narrow()
      ? fit({ x: parent.left, y: parent.top }, w, h)
      : fit({ x: parent.right + 4, y: subOpen.from.top - 6, flipX: parent.left - 4, flipY: subOpen.from.bottom + 6 }, w, h)
    setSub({ ...subOpen, at })
  }, [subOpen])

  // Outside clicks, scrolling and resizing close the menu.
  useEffect(() => {
    if (!open) return
    const away = (e: PointerEvent) => {
      const t = e.target as Node
      if (root.current?.contains(t) || subRef.current?.contains(t)) return
      closeMenu()
      if (e.pointerType === 'touch') swallowNextClick()
    }
    const scroll = (e: Event) => { if (!root.current?.contains(e.target as Node) && !subRef.current?.contains(e.target as Node)) closeMenu() }
    window.addEventListener('pointerdown', away, true)
    window.addEventListener('scroll', scroll, true)
    window.addEventListener('resize', closeMenu)
    open.owner?.classList.add('menu-open')
    // Cards get their ring only when the menu came from the keyboard.
    if (open.keyboard) open.owner?.classList.add('menu-key')
    const owner = open.owner
    const back = open.returnFocus
    const panel = root.current
    return () => {
      window.removeEventListener('pointerdown', away, true)
      window.removeEventListener('scroll', scroll, true)
      window.removeEventListener('resize', closeMenu)
      owner?.classList.remove('menu-open', 'menu-key')
      if (back?.isConnected && (document.activeElement === document.body || panel?.contains(document.activeElement))) back.focus({ preventScroll: true })
    }
  }, [open])

  if (!open) return null

  const openSub = (item: MenuItem, index: number, el: HTMLButtonElement, focus: boolean) => {
    if (!item.submenu || item.disabled) return
    if (subOpen?.index !== index) setSub({ menu: open, index, item, from: el.getBoundingClientRect(), at: null })
    if (focus) requestAnimationFrame(() => requestAnimationFrame(() => items(subRef.current)[0]?.focus({ preventScroll: true })))
  }
  const pick = (item: MenuItem, index: number, el: HTMLButtonElement) => {
    if (item.disabled) return
    if (item.submenu) return openSub(item, index, el, true)
    closeMenu()
    item.onSelect?.()
  }
  const move = (panel: HTMLElement | null, by: number | 'first' | 'last') => {
    const list = items(panel)
    if (!list.length) return
    const at = list.findIndex((x) => x === document.activeElement)
    const next = by === 'first' ? 0 : by === 'last' ? list.length - 1 : (at + by + list.length) % list.length
    list[next].focus({ preventScroll: true })
  }
  const onKey = (e: React.KeyboardEvent<HTMLDivElement>) => {
    const panel = e.currentTarget
    const isSub = panel.classList.contains('sub')
    const k = e.key
    if (k === 'ArrowDown') move(panel, 1)
    else if (k === 'ArrowUp') move(panel, -1)
    else if (k === 'Home') move(panel, 'first')
    else if (k === 'End') move(panel, 'last')
    else if (k === 'Escape') closeMenu()
    else if (k === 'Tab') closeMenu()
    else if (k === 'ArrowRight' && !isSub) {
      const el = document.activeElement as HTMLButtonElement
      const all = Array.from(panel.querySelectorAll<HTMLButtonElement>(':scope > button[role^="menuitem"]'))
      const i = all.indexOf(el)
      const item = open.spec.groups.flat()[i]
      if (item?.submenu) openSub(item, i, el, true)
      else return
    } else if (k === 'ArrowLeft' && isSub) {
      const parent = panel.previousElementSibling?.querySelectorAll<HTMLButtonElement>(':scope > button[role^="menuitem"]')[subOpen?.index ?? 0]
      setSub(null)
      parent?.focus({ preventScroll: true })
    } else return
    e.preventDefault()
    e.stopPropagation()
  }

  return (
    <>
      <Panel label={open.spec.label} groups={open.spec.groups} width={open.spec.width} place={rootPlace} panelRef={root} openIndex={subOpen?.index ?? null}
        onKey={onKey} onPick={pick}
        onItemEnter={(item, i, el) => {
          el.focus({ preventScroll: true })
          if (item.submenu) openSub(item, i, el, false)
          else if (subOpen && !narrow()) setSub(null)
        }} />
      {subOpen?.item.submenu && (
        <Panel sub label={subOpen.item.submenuLabel ?? subOpen.item.label} groups={subOpen.item.submenu} place={subOpen.at} panelRef={subRef}
          openIndex={null} onKey={onKey} onPick={pick} onItemEnter={(_, __, el) => el.focus({ preventScroll: true })} />
      )}
    </>
  )
}

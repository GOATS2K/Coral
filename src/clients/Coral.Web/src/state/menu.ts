import { atom, getDefaultStore } from 'jotai'
import type { ReactNode } from 'react'

export interface MenuItem {
  label: string
  icon?: ReactNode
  onSelect?: () => void
  destructive?: boolean
  disabled?: boolean
  submenu?: MenuItem[][]
  /** Accessible name for the submenu. */
  submenuLabel?: string
  /** Sort menus: a menuitemradio with this state. */
  checked?: boolean
  /** Secondary text at the right (the album's name, an artist's role). */
  detail?: string
  /** A small heading row, not an item ("Artists"). */
  header?: boolean
}

/** A menu is groups of items; groups are drawn with hairline separators between them. */
export interface MenuSpec {
  label: string
  /** Narrower menus, e.g. sort (220). */
  width?: number
  groups: MenuItem[][]
}

export interface OpenMenu {
  spec: MenuSpec
  /** ··· opens under the button, right edges aligned; right-click opens at the pointer. */
  anchor?: { left: number; right: number; top: number; bottom: number }
  point?: { x: number; y: number }
  /** Focus goes back here when the menu closes. */
  returnFocus: HTMLElement | null
  /** The row or card the menu belongs to: it keeps its highlight (cards get a ring) while the menu is open. */
  owner: HTMLElement | null
  /** Opened from the keyboard: the first item gets focus. Opened by pointer: the menu itself does. */
  keyboard?: boolean
}

export const menuAtom = atom<OpenMenu | null>(null)
const store = getDefaultStore()

function rect(el: Element) {
  const r = el.getBoundingClientRect()
  return { left: r.left, right: r.right, top: r.top, bottom: r.bottom }
}

/** From a ··· button (or the focused row's ··· for Shift+F10 and the Menu key). */
export function openMenuAt(spec: MenuSpec, button: HTMLElement, owner: HTMLElement | null = null, keyboard = false) {
  store.set(menuAtom, { spec, anchor: rect(button), returnFocus: button, owner, keyboard })
}

/** From a right-click: replaces the browser's menu. */
export function openMenuAtPointer(spec: MenuSpec, e: React.MouseEvent, owner: HTMLElement | null = null) {
  e.preventDefault()
  store.set(menuAtom, { spec, point: { x: e.clientX, y: e.clientY }, returnFocus: owner ?? (e.currentTarget as HTMLElement), owner: owner ?? (e.currentTarget as HTMLElement) })
}

export function closeMenu() {
  store.set(menuAtom, null)
}

/** Shift+F10 or the Menu key on a focused row or card. */
export function isMenuKey(e: React.KeyboardEvent) {
  return e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey)
}


/** Right-click and Shift+F10 / the Menu key on a card open its menu. */
export function menuProps(menu: () => MenuSpec) {
  return {
    onContextMenu: (e: React.MouseEvent<HTMLElement>) => openMenuAtPointer(menu(), e, e.currentTarget),
    onKeyDown: (e: React.KeyboardEvent<HTMLElement>) => {
      if (!isMenuKey(e)) return
      e.preventDefault()
      openMenuAt(menu(), e.currentTarget, e.currentTarget, true)
    },
  }
}

/** Below 768px a held finger opens the menu; iOS Safari never fires contextmenu. */
let press: { timer: ReturnType<typeof setTimeout>; x: number; y: number } | null = null
/** The row a long press opened the menu for, until the next touch: Android's contextmenu that follows doesn't open it again. */
let pressed: HTMLElement | null = null

/** The tap that ends a long press lands wherever the finger is, a menu item included: it does nothing. The same for a tap that closes a menu. */
export function swallowNextClick() {
  const swallow = (e: MouseEvent) => { e.preventDefault(); e.stopPropagation() }
  window.addEventListener('click', swallow, { capture: true, once: true })
  window.addEventListener('pointerdown', () => window.removeEventListener('click', swallow, true), { capture: true, once: true })
}

function cancelPress() {
  if (press) clearTimeout(press.timer)
  press = null
}

/** Right-click on a row, plus long-press for touch below 768px: 500 ms, cancelled by moving more than 10px or lifting. */
export function rowMenuProps(menu: () => MenuSpec) {
  return {
    onContextMenu: (e: React.MouseEvent<HTMLElement>) => {
      cancelPress()
      // Android also fires contextmenu on a long press: the menu is already open.
      if (pressed === e.currentTarget) return e.preventDefault()
      openMenuAtPointer(menu(), e, e.currentTarget)
    },
    onPointerDown: (e: React.PointerEvent<HTMLElement>) => {
      cancelPress()
      pressed = null
      if (e.pointerType !== 'touch' || window.innerWidth >= 768) return
      const owner = e.currentTarget
      const x = e.clientX
      const y = e.clientY
      press = {
        x, y,
        timer: setTimeout(() => {
          press = null
          pressed = owner
          swallowNextClick()
          store.set(menuAtom, { spec: menu(), point: { x, y }, returnFocus: owner, owner })
        }, 500),
      }
    },
    onPointerMove: (e: React.PointerEvent<HTMLElement>) => {
      if (press && Math.hypot(e.clientX - press.x, e.clientY - press.y) > 10) cancelPress()
    },
    onPointerUp: cancelPress,
    onPointerCancel: cancelPress,
  }
}

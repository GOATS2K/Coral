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


/** Right-click and Shift+F10 / the Menu key on a card open its menu (Round W4). */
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

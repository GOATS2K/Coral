/** How this browser names itself to the server (sign-in, register, local sign-in). */
const ua = navigator.userAgent
const os: 'MacOS' | 'Windows' | 'Linux' = ua.includes('Mac') ? 'MacOS' : ua.includes('Win') ? 'Windows' : 'Linux'
const osName = { MacOS: 'macOS', Windows: 'Windows', Linux: 'Linux' }[os]
const browser = /Edg\//.test(ua) ? 'Edge' : /Firefox\//.test(ua) ? 'Firefox' : /Chrome\//.test(ua) ? 'Chrome' : /Safari\//.test(ua) ? 'Safari' : 'Browser'

/** W8: the default name is "<Browser> on <OS>" ("Firefox on macOS"); the user can rename it in Settings. */
export const device = { name: `${browser} on ${osName}`, type: 'Web' as const, os }

/** Set when the user signs out, so local-network sign-in doesn't sign them straight back in. */
export const signedOutKey = 'coral.signedOut'

/**
 * The server's id for this browser profile (remote control contract): sent back on every sign-in so a profile stays
 * one device. Stored per profile, so every tab shares it.
 */
const deviceIdKey = 'coral.deviceId'
export const savedDeviceId = () => localStorage.getItem(deviceIdKey) ?? undefined
export function saveDeviceId(id: string | undefined) {
  if (id) localStorage.setItem(deviceIdKey, id)
}

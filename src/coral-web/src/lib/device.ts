/** How this browser names itself to the server (sign-in, register, local sign-in). */
const ua = navigator.userAgent
const os: 'MacOS' | 'Windows' | 'Linux' = ua.includes('Mac') ? 'MacOS' : ua.includes('Win') ? 'Windows' : 'Linux'
export const device = { name: os === 'MacOS' ? 'Web on Mac' : 'Web browser', type: 'Web' as const, os }

/** Set when the user signs out, so local-network sign-in doesn't sign them straight back in. */
export const signedOutKey = 'coral.signedOut'

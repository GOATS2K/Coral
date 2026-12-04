/** Lets menus (built outside React) navigate. The shell registers react-router's navigate on mount. */
let navigate: (to: string) => void = (to) => { window.location.assign(to) }

export function setNavigator(fn: (to: string) => void) { navigate = fn }
export function go(to: string) { navigate(to) }

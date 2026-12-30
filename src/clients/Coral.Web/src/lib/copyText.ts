/**
 * Copies a text that may still be on its way. Call it in the click itself: Safari takes a promise then, and no text
 * after a wait. A page on plain http (many home servers) has no clipboard API, so there a hidden field is copied.
 */
export async function copyText(text: string | Promise<string>) {
  // Only on https and localhost, whatever the types say
  const clipboard = navigator.clipboard as Clipboard | undefined
  if (clipboard && typeof text !== 'string' && typeof ClipboardItem !== 'undefined') {
    return clipboard.write([new ClipboardItem({ 'text/plain': text.then((t) => new Blob([t], { type: 'text/plain' })) })])
  }
  if (clipboard) return clipboard.writeText(await text)
  const field = document.createElement('textarea')
  field.value = await text
  field.readOnly = true
  field.style.cssText = 'position:fixed;opacity:0'
  const focused = document.activeElement
  // An open dialog takes the focus from everything outside it
  ;(document.querySelector('dialog[open]') ?? document.body).append(field)
  field.select()
  const copied = document.execCommand('copy')
  field.remove()
  if (focused instanceof HTMLElement) focused.focus()
  if (!copied) throw new Error('The browser did not copy')
}

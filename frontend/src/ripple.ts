/**
 * Material-style touch ripple. Any element matching RIPPLE_SELECTOR gets a
 * ripple span on pointerdown. Pure CSS animation, no state.
 */
const RIPPLE_SELECTOR = '.btn, .nav-item, .icon-btn, .seg button, .tab, .cal-event, .cal-ev, .chip-action'

export function initRipples() {
  document.addEventListener('pointerdown', (e) => {
    const host = (e.target as HTMLElement | null)?.closest(RIPPLE_SELECTOR) as HTMLElement | null
    if (!host || host.hasAttribute('disabled')) return
    const rect = host.getBoundingClientRect()
    const size = Math.max(rect.width, rect.height) * 2.1
    const ink = document.createElement('span')
    ink.className = 'ripple-ink'
    ink.style.width = ink.style.height = `${size}px`
    ink.style.left = `${e.clientX - rect.left - size / 2}px`
    ink.style.top = `${e.clientY - rect.top - size / 2}px`
    host.appendChild(ink)
    window.setTimeout(() => ink.remove(), 650)
  }, { passive: true })
}

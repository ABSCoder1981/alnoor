import { useEffect, useId, useRef, type ReactNode } from 'react'

interface Props {
  open: boolean
  title: string
  children?: ReactNode
  confirmLabel: string
  busy?: boolean
  onConfirm: () => void
  onCancel: () => void
  /** The button that opens it; the box appears right above it. */
  trigger: ReactNode
}

/**
 * A small confirmation that opens next to the button that asked for it (owner request 2026-12-11: "End class" asked
 * for confirmation far away at the bottom of the page). Escape or a click outside cancels; Cancel gets the focus.
 */
export function ConfirmPopover({ open, title, children, confirmLabel, busy, onConfirm, onCancel, trigger }: Props) {
  const titleId = useId()
  const boxRef = useRef<HTMLDivElement>(null)
  const cancelRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open) return
    cancelRef.current?.focus()
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onCancel()
    const onPointer = (e: PointerEvent) => {
      if (boxRef.current && !boxRef.current.parentElement?.contains(e.target as Node)) onCancel()
    }
    document.addEventListener('keydown', onKey)
    document.addEventListener('pointerdown', onPointer)
    return () => {
      document.removeEventListener('keydown', onKey)
      document.removeEventListener('pointerdown', onPointer)
    }
  }, [open, onCancel])

  return (
    <span className="popover-anchor">
      {trigger}
      {open && (
        <div ref={boxRef} className="popover" role="alertdialog" aria-labelledby={titleId}>
          <h3 id={titleId}>{title}</h3>
          {children}
          <div className="dialog-actions">
            <button ref={cancelRef} type="button" className="secondary" onClick={onCancel} disabled={busy}>
              Cancel
            </button>
            <button type="button" className="danger" onClick={onConfirm} disabled={busy}>
              {busy ? 'Please wait…' : confirmLabel}
            </button>
          </div>
        </div>
      )}
    </span>
  )
}

import { useEffect, useRef, type ReactNode } from 'react'

interface Props {
  open: boolean
  title: string
  children?: ReactNode
  buttonLabel: string
  onClose: () => void
}

/** A message that needs one acknowledgement (e.g. "The class has ended" → End). Native <dialog>, like ConfirmDialog. */
export function NoticeDialog({ open, title, children, buttonLabel, onClose }: Props) {
  const ref = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    // Opened as a modal so it sits in the middle of the screen above everything. (It used to be opened with the
    // open attribute, which shows it in place, at the end of the page: the teacher had to scroll down to find it.)
    if (open && !dialog.open) {
      if (typeof dialog.showModal === 'function') dialog.showModal()
      else dialog.setAttribute('open', '') // Test environments without showModal.
    }
    if (!open && dialog.open) dialog.close?.()
  }, [open])

  if (!open) return null

  return (
    <dialog
      ref={ref}
      className="dialog"
      aria-labelledby="notice-title"
      onCancel={(e) => {
        e.preventDefault()
        onClose()
      }}
    >
      <h2 id="notice-title">{title}</h2>
      {children}
      <div className="dialog-actions">
        <button type="button" onClick={onClose} autoFocus>
          {buttonLabel}
        </button>
      </div>
    </dialog>
  )
}

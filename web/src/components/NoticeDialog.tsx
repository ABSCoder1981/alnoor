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
    if (open && !dialog.open) dialog.showModal?.()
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
      open={open}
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

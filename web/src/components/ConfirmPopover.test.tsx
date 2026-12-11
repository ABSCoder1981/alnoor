import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ConfirmPopover } from './ConfirmPopover'

function Harness({ onConfirm }: { onConfirm: () => void }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <p>Outside</p>
      <ConfirmPopover
        open={open}
        title="End the class for everyone?"
        confirmLabel="End class"
        onCancel={() => setOpen(false)}
        onConfirm={onConfirm}
        trigger={
          <button type="button" onClick={() => setOpen(true)}>
            End class
          </button>
        }
      />
    </>
  )
}

describe('ConfirmPopover', () => {
  afterEach(() => cleanup())

  it('opens next to its button, focuses Cancel and confirms', async () => {
    const onConfirm = vi.fn()
    render(<Harness onConfirm={onConfirm} />)
    await userEvent.click(screen.getByRole('button', { name: 'End class' }))

    const box = screen.getByRole('alertdialog', { name: 'End the class for everyone?' })
    // Rendered beside the trigger (same anchor), not at the end of the page.
    expect(box.parentElement?.querySelector('button')?.textContent).toBe('End class')
    expect(document.activeElement?.textContent).toBe('Cancel')

    const buttons = screen.getAllByRole('button', { name: 'End class' })
    await userEvent.click(buttons[buttons.length - 1])
    expect(onConfirm).toHaveBeenCalledOnce()
  })

  it('closes with Escape and with a click outside', async () => {
    render(<Harness onConfirm={vi.fn()} />)
    await userEvent.click(screen.getByRole('button', { name: 'End class' }))
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('alertdialog')).toBeNull()

    await userEvent.click(screen.getByRole('button', { name: 'End class' }))
    await userEvent.click(screen.getByText('Outside'))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})

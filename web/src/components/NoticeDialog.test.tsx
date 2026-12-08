import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { NoticeDialog } from './NoticeDialog'

describe('NoticeDialog', () => {
  afterEach(() => cleanup())

  it('shows the message with one button that closes it', async () => {
    const onClose = vi.fn()
    render(
      <NoticeDialog open title="Class ended" buttonLabel="End" onClose={onClose}>
        <p>The class has ended.</p>
      </NoticeDialog>,
    )

    expect(screen.getByRole('heading', { name: 'Class ended' })).toBeTruthy()
    expect(screen.getByText('The class has ended.')).toBeTruthy()
    expect(screen.getAllByRole('button')).toHaveLength(1)

    await userEvent.click(screen.getByRole('button', { name: 'End' }))
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it('renders nothing while closed', () => {
    render(<NoticeDialog open={false} title="Class ended" buttonLabel="End" onClose={() => {}} />)
    expect(screen.queryByRole('heading')).toBeNull()
  })
})

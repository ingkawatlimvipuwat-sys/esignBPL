import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import '../i18n'
import { StatusChip } from './StatusChip'

describe('StatusChip', () => {
  it('always renders a text label and an icon', () => {
    render(<StatusChip status="Draft" />)
    const chip = screen.getByText(/draft|ฉบับร่าง/i)
    expect(chip.closest('[data-status]')?.querySelector('svg')).not.toBeNull()
  })
})

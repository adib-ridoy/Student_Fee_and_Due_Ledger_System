import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach } from 'vitest'

// Each test gets a fresh rendered tree so app state and pending effects cannot leak between workflows.
afterEach(() => {
  cleanup()
  localStorage.clear()
})

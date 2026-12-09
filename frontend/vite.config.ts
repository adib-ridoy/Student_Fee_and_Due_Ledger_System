import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // Proxy local API calls to ASP.NET so the browser does not need cross-origin access.
    proxy: {
      '/branches': 'http://localhost:8080',
      '/programs': 'http://localhost:8080',
      '/courses': 'http://localhost:8080',
      '/students': 'http://localhost:8080',
      '/payments': 'http://localhost:8080',
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    clearMocks: true,
    // Keep readable console output while also generating a report for CI artifacts.
    reporters: ['default', 'junit'],
    outputFile: {
      junit: './test-results/frontend-junit.xml',
    },
  },
})

import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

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
})

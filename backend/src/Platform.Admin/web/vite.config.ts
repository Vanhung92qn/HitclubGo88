import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// The admin SPA is served at the admin host's own origin by Kestrel (copied into wwwroot at image build time);
// its API calls go to that same origin, so no base path or proxy is configured here.
export default defineConfig({
  plugins: [react()],
  build: { outDir: 'dist', emptyOutDir: true },
})

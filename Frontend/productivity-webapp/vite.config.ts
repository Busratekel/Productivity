import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    open: true,
    proxy: {
      '/api': {
        target: 'http://localhost:7001', // Backend API adresi
        changeOrigin: true,
      },
    },
  },
  build: {
    rollupOptions: {
      external: ['react', 'react-dom'],
    },
  },
});

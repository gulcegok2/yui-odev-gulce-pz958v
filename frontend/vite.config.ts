import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The browser calls /api on the same origin. Vite forwards those requests to the local ASP.NET API.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:8080', changeOrigin: true },
      '/health': { target: 'http://localhost:8080', changeOrigin: true },
    },
  },
});

import { defineConfig } from 'vite';

export default defineConfig({
  base: './',
  server: { port: 4318, strictPort: true },
  build: { target: 'es2022' },
});

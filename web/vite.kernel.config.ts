import { defineConfig } from "vite";

// Builds the browser-only session kernel package served from /app/kernel/<version>/.
// The main web bundle and the Linux host never import this entry.
export default defineConfig({
  base: "./",
  publicDir: false,
  build: {
    outDir: "../web-kernel",
    emptyOutDir: false,
    target: "es2022",
    sourcemap: false,
    minify: true,
    lib: {
      entry: "src/kernel/browser/kernel.ts",
      formats: ["es"],
      fileName: () => "kernel.js",
    },
    rollupOptions: {
      output: {
        inlineDynamicImports: true,
      },
    },
  },
});

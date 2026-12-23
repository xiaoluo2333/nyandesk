import { defineConfig } from "vite";

// Separate hidden admin bundle. Served only below the random /admin/safe-{code}
// path and excluded from the Linux desktop host artifact.
export default defineConfig({
  root: "admin",
  base: "./",
  build: {
    outDir: "../dist/admin",
    emptyOutDir: true,
    target: "es2022",
    sourcemap: false,
    rollupOptions: {
      output: {
        entryFileNames: "assets/admin-[hash].js",
        chunkFileNames: "assets/admin-chunk-[hash].js",
        assetFileNames: "assets/admin-[hash][extname]",
      },
    },
  },
});

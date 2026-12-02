import type { MetadataRoute } from "next";

export default function manifest(): MetadataRoute.Manifest {
  return {
    name: "Production Control Monitoring System",
    short_name: "Production Control",
    description: "Production Control Monitoring System for PT YKK AP Indonesia",
    start_url: "/",
    scope: "/",
    display: "standalone",
    background_color: "#ffffff",
    theme_color: "#0799c9",
    icons: [
      { src: "/images/pwa/icon-192.png", sizes: "192x192", type: "image/png" },
      { src: "/images/pwa/icon-512.png", sizes: "512x512", type: "image/png" },
    ],
  };
}

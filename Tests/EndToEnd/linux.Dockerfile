# Laufzeitumgebung fuer den Linux-Build ohne Bildschirm (Software-OpenGL).
FROM ubuntu:24.04
RUN apt-get update && apt-get install -y --no-install-recommends xvfb xauth libgl1 libgl1-mesa-dri libglx-mesa0 libegl1 libvulkan1 mesa-vulkan-drivers libasound2t64 \
    libxcursor1 libxrandr2 libxinerama1 libxi6 libxss1 libgtk-3-0t64 libudev1 ca-certificates && rm -rf /var/lib/apt/lists/*

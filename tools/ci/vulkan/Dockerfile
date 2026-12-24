# The engine of the tests, able to draw with Vulkan on a machine without a GPU ([tests <name> vulkan], ci.yml).
ARG ENGINE
FROM $ENGINE
RUN apt-get update && apt-get install -y --no-install-recommends gcc libc6-dev libvulkan-dev mesa-vulkan-drivers vulkan-tools
COPY processor_as_gpu.c /tmp/
COPY processor_as_gpu.json /usr/share/vulkan/implicit_layer.d/
RUN gcc -Wall -Werror -shared -fPIC -o /usr/local/lib/libprocessor_as_gpu.so /tmp/processor_as_gpu.c && vulkaninfo --summary | grep -q INTEGRATED_GPU

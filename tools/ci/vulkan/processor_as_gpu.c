// Unity passes over a Vulkan device that is a processor and goes back to OpenGL. This layer says of Mesa's device for processors
// that it is a GPU, so that the engine tests can draw with Vulkan where there is none ([tests <name> vulkan], ci.yml).
#include <string.h>
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>

static PFN_vkGetInstanceProcAddr below;
static PFN_vkGetPhysicalDeviceProperties properties_below;
static PFN_vkGetPhysicalDeviceProperties2 properties2_below;

static void call_it_a_gpu(VkPhysicalDeviceProperties *p)
{
    if (p->deviceType == VK_PHYSICAL_DEVICE_TYPE_CPU) p->deviceType = VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU;
}

static VKAPI_ATTR void VKAPI_CALL properties(VkPhysicalDevice device, VkPhysicalDeviceProperties *p)
{
    properties_below(device, p);
    call_it_a_gpu(p);
}

static VKAPI_ATTR void VKAPI_CALL properties2(VkPhysicalDevice device, VkPhysicalDeviceProperties2 *p)
{
    properties2_below(device, p);
    call_it_a_gpu(&p->properties);
}

static VKAPI_ATTR VkResult VKAPI_CALL create(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *memory, VkInstance *instance)
{
    VkLayerInstanceCreateInfo *link = (VkLayerInstanceCreateInfo *)info->pNext;
    while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO))
        link = (VkLayerInstanceCreateInfo *)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED;
    below = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    VkResult result = ((PFN_vkCreateInstance)below(VK_NULL_HANDLE, "vkCreateInstance"))(info, memory, instance);
    if (result != VK_SUCCESS) return result;
    properties_below = (PFN_vkGetPhysicalDeviceProperties)below(*instance, "vkGetPhysicalDeviceProperties");
    properties2_below = (PFN_vkGetPhysicalDeviceProperties2)below(*instance, "vkGetPhysicalDeviceProperties2");
    if (!properties2_below) properties2_below = (PFN_vkGetPhysicalDeviceProperties2)below(*instance, "vkGetPhysicalDeviceProperties2KHR");
    return result;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL find(VkInstance instance, const char *name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)find;
    if (!strcmp(name, "vkCreateInstance")) return (PFN_vkVoidFunction)create;
    if (!strcmp(name, "vkGetPhysicalDeviceProperties")) return (PFN_vkVoidFunction)properties;
    if (!strcmp(name, "vkGetPhysicalDeviceProperties2") || !strcmp(name, "vkGetPhysicalDeviceProperties2KHR"))
        return properties2_below ? (PFN_vkVoidFunction)properties2 : NULL;
    return below ? below(instance, name) : NULL;
}

VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface *layer)
{
    layer->loaderLayerInterfaceVersion = 2;
    layer->pfnGetInstanceProcAddr = find;
    layer->pfnGetDeviceProcAddr = NULL;
    layer->pfnGetPhysicalDeviceProcAddr = NULL;
    return VK_SUCCESS;
}

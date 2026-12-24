> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Custom border colour feature detection

A Vulkan 1.0 instance should query the optional features through
the enabled VK_KHR_get_physical_device_properties2 extension.

When a sampler specifies VK_FORMAT_UNDEFINED, both
customBorderColors and customBorderColorWithoutFormat are needed.

Enable the extension only when the required query and features
are available. Preserve the standard border colours and use a
floating-point transparent-black fallback for custom colours.

References:
https://docs.vulkan.org/refpages/latest/refpages/source/vkGetPhysicalDeviceFeatures2.html
https://docs.vulkan.org/refpages/latest/refpages/source/VkPhysicalDeviceCustomBorderColorFeaturesEXT.html

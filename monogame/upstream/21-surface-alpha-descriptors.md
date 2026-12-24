> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Unsupported surface alpha and empty descriptor bindings

## Surface composition

Swapchain creation assumes that opaque composition is supported.
Select a mode from supportedCompositeAlpha, preferring opaque.

## Descriptor bindings

Graphics programs without resource bindings can reach
vkCmdBindDescriptorSets with descriptorSetCount equal to zero.
Skip the command when no descriptor sets need binding.

## Verification

Exercise swapchain creation and recreation with Vulkan validation.
Draw with resource-free and resource-backed graphics programs.
Test the non-opaque fallback on a surface that requires it.

using System;
using Silk.NET.Vulkan;
using SkiaSharp.Tests;
using Xunit;

namespace SkiaSharp.Vulkan.Tests
{
	[Collection(VulkanGpuRenderingCollection.Name)]
	public unsafe class VulkanImageStateTest : VKTest
	{
		[Trait(Traits.Category.Key, Traits.Category.Values.Gpu)]
		[Fact]
		public void FlushTransitionsWrappedImageAndUpdatesTrackedLayout()
		{
			using var ctx = CreateSilkVkContext();
			var vk = ctx.Api;
			using var extensions = new GRVkExtensions();
			extensions.Initialize(ctx.GetProc, ctx.Instance, ctx.PhysicalDevice);
			using var backend = new GRVkBackendContext
			{
				VkInstance = ctx.Instance.Handle,
				VkPhysicalDevice = ctx.PhysicalDevice.Handle,
				VkDevice = ctx.Device.Handle,
				VkQueue = ctx.GraphicsQueue.Handle,
				GraphicsQueueIndex = ctx.GraphicsFamily,
				MaxAPIVersion = SilkVkContext.ApiVersion,
				Extensions = extensions,
				GetProcedureAddress = ctx.BaseGetProc,
			};
			using var context = GRContext.CreateVulkan(backend);
			Assert.NotNull(context);
			const ImageUsageFlags usage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit |
				ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit;
			var createInfo = new ImageCreateInfo
			{
				SType = StructureType.ImageCreateInfo,
				ImageType = ImageType.Type2D,
				Format = Format.R8G8B8A8Unorm,
				Extent = new Extent3D(32, 32, 1),
				MipLevels = 1,
				ArrayLayers = 1,
				Samples = SampleCountFlags.Count1Bit,
				Tiling = ImageTiling.Optimal,
				Usage = usage,
				SharingMode = SharingMode.Exclusive,
				InitialLayout = ImageLayout.Undefined,
			};
			Assert.Equal(Result.Success, vk.CreateImage(ctx.Device, &createInfo, null, out var image));
			DeviceMemory memory = default;
			try
			{
				vk.GetImageMemoryRequirements(ctx.Device, image, out var requirements);
				vk.GetPhysicalDeviceMemoryProperties(ctx.PhysicalDevice, out var properties);
				uint memoryIndex = uint.MaxValue;
				for (uint index = 0; index < properties.MemoryTypeCount; index++)
				{
					if ((requirements.MemoryTypeBits & (1u << (int)index)) != 0 &&
						(properties.MemoryTypes[(int)index].PropertyFlags & MemoryPropertyFlags.DeviceLocalBit) != 0)
					{
						memoryIndex = index;
						break;
					}
				}
				Assert.NotEqual(uint.MaxValue, memoryIndex);
				var allocation = new MemoryAllocateInfo
				{
					SType = StructureType.MemoryAllocateInfo,
					AllocationSize = requirements.Size,
					MemoryTypeIndex = memoryIndex,
				};
				Assert.Equal(Result.Success, vk.AllocateMemory(ctx.Device, &allocation, null, out memory));
				Assert.Equal(Result.Success, vk.BindImageMemory(ctx.Device, image, memory, 0));
				var info = new GRVkImageInfo
				{
					Image = image.Handle,
					Alloc = new GRVkAlloc { Memory = memory.Handle, Size = requirements.Size },
					ImageTiling = (uint)ImageTiling.Optimal,
					ImageLayout = (uint)ImageLayout.Undefined,
					Format = (uint)Format.R8G8B8A8Unorm,
					ImageUsageFlags = (uint)usage,
					SampleCount = 1,
					LevelCount = 1,
					CurrentQueueFamily = ctx.GraphicsFamily,
					SharingMode = (uint)SharingMode.Exclusive,
				};
				using (var target = new GRBackendRenderTarget(32, 32, info))
				using (var texture = new GRBackendTexture(32, 32, info))
				using (var surface = SKSurface.Create(context, target, GRSurfaceOrigin.TopLeft, SKColorType.Rgba8888))
				{
					Assert.NotNull(surface);
					Assert.True(target.GetVkImageInfo(out var initial));
					Assert.Equal(image.Handle, initial.Image);
					Assert.Equal((uint)ImageLayout.Undefined, initial.ImageLayout);
					surface.Canvas.Clear(SKColors.Red);
					Assert.True(context.FlushVulkanSurface(surface, (uint)ImageLayout.TransferSrcOptimal, ctx.GraphicsFamily));
					context.Submit(true);
					Assert.True(target.GetVkImageInfo(out var transferred));
					Assert.Equal((uint)ImageLayout.TransferSrcOptimal, transferred.ImageLayout);
					Assert.Equal(ctx.GraphicsFamily, transferred.CurrentQueueFamily);
					texture.SetVkImageLayout(transferred.ImageLayout);
					Assert.True(texture.GetVkImageInfo(out var textureInfo));
					Assert.Equal(transferred.ImageLayout, textureInfo.ImageLayout);
					surface.Canvas.Clear(SKColors.Blue);
					Assert.True(context.FlushVulkanSurface(surface, (uint)ImageLayout.ColorAttachmentOptimal, ctx.GraphicsFamily));
					context.Submit(true);
					Assert.True(target.GetVkImageInfo(out var rendered));
					Assert.Equal((uint)ImageLayout.ColorAttachmentOptimal, rendered.ImageLayout);
					target.SetVkImageLayout(rendered.ImageLayout);
					using var raster = SKSurface.Create(new SKImageInfo(32, 32));
					Assert.False(context.FlushVulkanSurface(raster, (uint)ImageLayout.TransferSrcOptimal, ctx.GraphicsFamily));
				}
			}
			finally
			{
				context.Flush(true, true);
				context.PurgeResources();
				vk.DeviceWaitIdle(ctx.Device);
				vk.DestroyImage(ctx.Device, image, null);
				if (memory.Handle != 0)
					vk.FreeMemory(ctx.Device, memory, null);
			}
		}
	}
}

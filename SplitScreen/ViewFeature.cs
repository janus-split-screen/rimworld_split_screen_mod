using System;
using System.Collections.Generic;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using RimWorld.Planet;
using RimWorldWaylith;
using RimWorldWaylith.Rendering;
using UnityEngine;
using UnityStubs.Rendering;
using Verse;
using Waylith;
using Waylith.Graphics;
using Waylith.Rendering;

namespace SplitScreen;

/// Renders one player's map into targets of the size of their region, with a renderer of its own, so that water and
/// anything else that looks at the screen is right, then copies it into the scene.
public sealed class ViewFeature : IRenderFeature, IDisposable {
    private static EngineApplication App => EngineApplication.Instance;
    private readonly Player player;
    private readonly int x, y, w, h;
    private readonly bool first;
    private readonly SceneColorTargets targets;
    private readonly MapRenderFeature inner;
    private readonly IRenderPass[] passes;
    private readonly DrawItemFactory maker;
    private MeshDrawCommand[] commands = Array.Empty<MeshDrawCommand>();

    public bool IsActive { get; private set; }
    public IReadOnlyList<IRenderPass> Passes => passes;

    private ViewFeature(Player p) {
        player = p;
        x = (int) p.Region.x; y = (int) p.Region.y; w = (int) p.Region.width; h = (int) p.Region.height;
        first = p.Index == 0;
        var rc = App.RenderContext;
        targets = new SceneColorTargets(App.GraphicsDevice, rc.ColorFormat, rc.DepthFormat, "SplitScreen" + p.Index);
        inner = new MapRenderFeature(App.GraphicsDevice, rc, App.FrameRenderer.RenderToMainThread, targets);
        Size(rc);
        // The engine keeps the values of a material once, and fills in those of the view that asks last. Water looks at the screen, so
        // every view has its own. Numbered apart from the game's, whose items come into the same renderer.
        maker = new DrawItemFactory(App.GraphicsDevice);
        maker.bindingCache.nextBindingId = (p.Index + 1) << 24;
        passes = new IRenderPass[] { new CopyPass(this, true), inner.mainPass, new CopyPass(this, false) };
    }

    /// Makes sure the player has a view that fits their region.
    public static void Ensure(Player p) {
        if (p.View is { } v && v.x == (int) p.Region.x && v.y == (int) p.Region.y && v.w == (int) p.Region.width && v.h == (int) p.Region.height) return;
        p.View?.Remove();
        p.View = new ViewFeature(p);
        var fr = App.FrameRenderer;
        int at = Array.IndexOf(fr._features, Bootstrap._mapFeature) + 1;
        while (at < fr._features.Length && fr._features[at] is ViewFeature o && o.player.Index < p.Index) at++;
        fr.InsertFeature(at, p.View);
    }

    public void Remove() {
        App.FrameRenderer.RemoveFeature(this);
        if (player.View == this) player.View = null;
    }

    private void Size(IRenderContext rc) {
        targets.EnsureSized(rc.FramesInFlight, w, h);
        inner.sceneGrabTargets.SetExtent(w, h);
        inner.waterDepthTargets.EnsureSized(rc.FramesInFlight, w, h);
    }

    public void OnRenderTargetRebuilt(IRenderTarget rt) {
        if (rt is IRenderContext rc) Size(rc);
        inner.mainPass.OnRenderTargetRebuilt(rt);
    }

    public object CaptureFrame(in FrameTiming timing) {
        IsActive = false;
        if (!Split.Active || player.Map == null || LongEventState.EventWithoutStandardWindowRunning) return null;
        using (Split.Enter(player)) return Capture(timing);
    }

    /// Like MapRenderFeature.CaptureFrame, but only with the draws that belong to this player.
    private object Capture(FrameTiming timing) {
        var snap = MeshDrawSubmission.CaptureFlushedSnapshot(App.GraphicsDevice);
        DrawTags.Resolve();
        var map = player.Map;
        map.waterInfo.SetTextures();
        var view = CameraViewFactory.GetView(player.Camera);
        GlobalShaderState.SetTexture(MapRenderFeature.WaterOutputTexId, inner.waterDepthTargets.Output);
        UnityBuiltinGlobals.Publish(player.Camera, view.View, view.ViewProjection);

        if (commands.Length < snap.CommandCount) commands = new MeshDrawCommand[Math.Max(snap.CommandCount, commands.Length * 2)];
        int n = 0;
        for (int i = 0; i < snap.CommandCount; i++) if (DrawTags.IsFor(i, player.Index)) commands[n++] = snap.Commands[i];
        inner.depthOrder.Compute(commands, n, view.View);

        List<FinalDrawItem> items = MeshDrawFrame.RentList(), persistent = MeshDrawFrame.RentList();
        List<SceneGrabPoint> grabs = null;
        string keywords = UnityEngine.Shader.GlobalKeywordKey;
        for (int i = 0; i < n; i++) {
            var item = maker.TryMake(in commands[i], snap.PropertyArena, keywords, i, null, inner.depthOrder[i]);
            if (item == null) continue;
            items.Add(item);
            MapRenderFeature.CollectSceneGrab(item, ref grabs);
        }
        foreach (var s in snap.PersistentSources)
            foreach (var item in s.DrawItemsReadOnly) { persistent.Add(item); MapRenderFeature.CollectSceneGrab(item, ref grabs); }
        persistent.Sort(DrawSortKeyComparer.Instance);
        grabs?.Sort((a, b) => a.Queue.CompareTo(b.Queue));

        var sun = System.Numerics.Vector3.UnitY;
        if (UnityEngine.Shader.TryGetGlobalVector(ShaderPropertyIDs.MapSunLightDirection, out var v)) sun = new(v.x, v.y, v.z);
        var sky = map.skyManager.CurSky.colors.sky * MapRenderFeature.MapBackgroundSkyMultiplier;
        var frame = MeshDrawFrame.Rent(timing.FrameNumber, view, items, persistent, sun);
        frame.BackgroundColor = new(sky.r, sky.g, sky.b, sky.a);
        frame.SceneGrabs = grabs;
        frame.PreserveSceneColor = Find.World?.renderer != null && WorldRendererUtility.WorldBackgroundNow && Find.WorldCamera != null;
        IsActive = true;
        return frame;
    }

    public void Dispose() {
        // These belong to all renderers, but each would dispose them.
        foreach (var r in new[] { inner.mainPass.renderer, inner.mainPass.waterRenderer }) { r.fallbackWhiteTexture = null; r.fallbackWhiteArrayTexture = null; }
        inner.Dispose();
        maker.Dispose();
        targets.Dispose();
    }

    /// Copies between the scene and this view: the planet behind a map in space before drawing, the picture after it.
    private sealed class CopyPass(ViewFeature f, bool backdrop) : IRenderPass {
        public byte PassId => RenderPassIds.MapMain;
        public PassAttachment Attachment => null;
        public bool PreBackbuffer => true;

        public void Record(in FrameContext ctx, object payload) {
            if (payload is not MeshDrawFrame frame || backdrop && !frame.PreserveSceneColor) return;
            int i = ctx.SubmissionFrameIndex;
            if ((uint) i >= (uint) f.targets.targets.Length || (uint) i >= (uint) Bootstrap._sceneTargets.targets.Length) return;
            VkImage scene = Bootstrap._sceneTargets.targets[i].Color.Image, mine = f.targets.targets[i].Color.Image;
            if (backdrop) Copy(ctx.CommandBuffer, scene, f.x, f.y, mine, 0, 0, f.w, f.h, true);
            else Copy(ctx.CommandBuffer, mine, 0, 0, scene, f.x, f.y, f.w, f.h, f.first && !frame.PreserveSceneColor);
        }

        private static void Copy(CommandBuffer cmd, VkImage from, int fx, int fy, VkImage to, int tx, int ty, int w, int h, bool discard) {
            const VkImageLayout read = VkImageLayout.ShaderReadOnlyOptimal, src = VkImageLayout.TransferSrcOptimal, dst = VkImageLayout.TransferDstOptimal;
            Span<VkImageMemoryBarrier> b = stackalloc VkImageMemoryBarrier[2];
            b[0] = SceneColorTargets.ColorBarrier(from, read, src, VkAccessFlags.ColorAttachmentWriteBit, VkAccessFlags.TransferReadBit);
            b[1] = SceneColorTargets.ColorBarrier(to, discard ? VkImageLayout.Undefined : read, dst, VkAccessFlags.ColorAttachmentWriteBit | VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferWriteBit);
            cmd.PipelineBarrier(VkPipelineStageFlags.FragmentShaderBit | VkPipelineStageFlags.ColorAttachmentOutputBit | VkPipelineStageFlags.TransferBit, VkPipelineStageFlags.TransferBit, VkDependencyFlags.None, default, default, b);
            var layers = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = 0, BaseArrayLayer = 0, LayerCount = 1 };
            var region = new VkImageCopy { SrcSubresource = layers, DstSubresource = layers, SrcOffset = new VkOffset3D(fx, fy, 0), DstOffset = new VkOffset3D(tx, ty, 0), Extent = new VkExtent3D(w, h, 1) };
            cmd.CopyImage(from, src, to, dst, new ReadOnlySpan<VkImageCopy>(in region));
            b[0] = SceneColorTargets.ColorBarrier(from, src, read, VkAccessFlags.TransferReadBit, VkAccessFlags.None);
            b[1] = SceneColorTargets.ColorBarrier(to, dst, read, VkAccessFlags.TransferWriteBit, VkAccessFlags.ShaderReadBit | VkAccessFlags.ColorAttachmentReadBit | VkAccessFlags.ColorAttachmentWriteBit);
            cmd.PipelineBarrier(VkPipelineStageFlags.TransferBit, VkPipelineStageFlags.FragmentShaderBit | VkPipelineStageFlags.ColorAttachmentOutputBit | VkPipelineStageFlags.TransferBit, VkDependencyFlags.None, default, default, b);
        }

        public void OnRenderTargetRebuilt(IRenderTarget t) { }
        public void Dispose() { }
    }
}

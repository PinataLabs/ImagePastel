// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

/// <summary>
/// Yields a tile's packets in the order the codestream holds them (T.800 B.12): one progression volume after
/// another, each in one of the five progression orders.
/// </summary>
/// <remarks>
/// Every volume sends, for each resolution level of each component in its range, the layers below its end that
/// no earlier volume sent. All precincts of a resolution level therefore share one count of layers sent.
/// </remarks>
internal sealed class PacketSequence
{
    private const int PositionBytes = 40;

    private readonly Tile tile;
    private readonly MemoryBudget budget;
    private readonly int[][] layersSent;

    public PacketSequence(Tile tile, MemoryBudget budget)
    {
        this.tile = tile;
        this.budget = budget;
        this.layersSent = new int[tile.Components.Length][];
        for (int c = 0; c < this.layersSent.Length; c++)
        {
            this.layersSent[c] = new int[tile.Components[c].Resolutions.Length];
        }
    }

    public IEnumerable<PacketAddress> Packets(CancellationToken cancellationToken)
    {
        foreach (ProgressionVolume volume in this.tile.Volumes)
        {
            int layerEnd = Math.Min(volume.LayerEnd, this.tile.Style.Layers);
            bool componentOutermost = volume.Order is ProgressionOrder.ComponentPositionResolutionLayer or ProgressionOrder.PositionComponentResolutionLayer;
            List<ResolutionRun> runs = this.CollectRuns(volume, layerEnd, componentOutermost);
            IEnumerable<PacketAddress> packets = volume.Order switch
            {
                ProgressionOrder.LayerResolutionComponentPosition => LayerFirst(runs, 0, runs.Count, layerEnd),
                ProgressionOrder.ResolutionLayerComponentPosition => this.ForEachGroup(runs, layerEnd, byComponent: false, positionFirst: false),
                ProgressionOrder.ResolutionPositionComponentLayer => this.ForEachGroup(runs, layerEnd, byComponent: false, positionFirst: true),
                ProgressionOrder.ComponentPositionResolutionLayer => this.ForEachGroup(runs, layerEnd, byComponent: true, positionFirst: true),
                _ => this.PositionFirst(runs, 0, runs.Count, layerEnd),
            };

            foreach (PacketAddress packet in packets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return packet;
            }

            foreach (ResolutionRun run in runs)
            {
                this.layersSent[run.Component][run.Resolution] = layerEnd;
            }
        }
    }

    /// <summary>Yields layer by layer, and within a layer run by run: the L-R-C-P order when the runs are sorted by resolution.</summary>
    private static IEnumerable<PacketAddress> LayerFirst(List<ResolutionRun> runs, int start, int end, int layerEnd)
    {
        int firstLayer = layerEnd;
        for (int i = start; i < end; i++)
        {
            firstLayer = Math.Min(firstLayer, runs[i].FirstLayer);
        }

        for (int layer = firstLayer; layer < layerEnd; layer++)
        {
            for (int i = start; i < end; i++)
            {
                ResolutionRun run = runs[i];
                if (run.FirstLayer > layer)
                {
                    continue;
                }

                for (int precinct = 0; precinct < run.PrecinctCount; precinct++)
                {
                    yield return new PacketAddress(run.Component, run.Resolution, precinct, layer);
                }
            }
        }
    }

    /// <summary>
    /// Lists the resolution levels of the volume that still have packets to send, sorted by resolution then
    /// component, or by component then resolution.
    /// </summary>
    private List<ResolutionRun> CollectRuns(ProgressionVolume volume, int layerEnd, bool componentOutermost)
    {
        List<ResolutionRun> runs = [];
        int componentEnd = Math.Min(volume.ComponentEnd, this.tile.Components.Length);
        if (componentOutermost)
        {
            for (int c = volume.ComponentStart; c < componentEnd; c++)
            {
                int resolutionEnd = Math.Min(volume.ResolutionEnd, this.tile.Components[c].Resolutions.Length);
                for (int r = volume.ResolutionStart; r < resolutionEnd; r++)
                {
                    this.AddRun(runs, c, r, layerEnd);
                }
            }
        }
        else
        {
            int resolutionEnd = Math.Min(volume.ResolutionEnd, this.MaxResolutions(volume.ComponentStart, componentEnd));
            for (int r = volume.ResolutionStart; r < resolutionEnd; r++)
            {
                for (int c = volume.ComponentStart; c < componentEnd; c++)
                {
                    if (r < this.tile.Components[c].Resolutions.Length)
                    {
                        this.AddRun(runs, c, r, layerEnd);
                    }
                }
            }
        }

        return runs;
    }

    private int MaxResolutions(int componentStart, int componentEnd)
    {
        int max = 0;
        for (int c = componentStart; c < componentEnd; c++)
        {
            max = Math.Max(max, this.tile.Components[c].Resolutions.Length);
        }

        return max;
    }

    private void AddRun(List<ResolutionRun> runs, int component, int resolution, int layerEnd)
    {
        int precincts = this.tile.Components[component].Resolutions[resolution].Precincts.Count;
        int firstLayer = this.layersSent[component][resolution];
        if (precincts > 0 && firstLayer < layerEnd)
        {
            runs.Add(new ResolutionRun(component, resolution, firstLayer, precincts));
        }
    }

    /// <summary>
    /// Splits the runs into groups that share a resolution, or a component, and yields each group in turn: by
    /// position, or layer by layer.
    /// </summary>
    private IEnumerable<PacketAddress> ForEachGroup(List<ResolutionRun> runs, int layerEnd, bool byComponent, bool positionFirst)
    {
        int start = 0;
        while (start < runs.Count)
        {
            int end = start + 1;
            while (end < runs.Count && (byComponent ? runs[end].Component == runs[start].Component : runs[end].Resolution == runs[start].Resolution))
            {
                end++;
            }

            foreach (PacketAddress packet in positionFirst ? this.PositionFirst(runs, start, end, layerEnd) : LayerFirst(runs, start, end, layerEnd))
            {
                yield return packet;
            }

            start = end;
        }
    }

    /// <summary>
    /// Yields precinct by precinct, in the order of the precincts' positions on the reference grid, and all layers
    /// of a precinct together (T.800 B.12.1.3 to B.12.1.5). Precincts at one position go by component, then resolution.
    /// </summary>
    private IEnumerable<PacketAddress> PositionFirst(List<ResolutionRun> runs, int start, int end, int layerEnd)
    {
        long count = 0;
        for (int i = start; i < end; i++)
        {
            count += runs[i].PrecinctCount;
        }

        this.budget.ChargeArray(count, PositionBytes);

        // The precincts of each run are in order already, so the runs only have to be merged.
        SortedSet<PrecinctPosition> next = [];
        for (int i = start; i < end; i++)
        {
            next.Add(this.Position(runs[i], 0));
        }

        while (next.Count > 0)
        {
            PrecinctPosition position = next.Min;
            next.Remove(position);
            int precinct = position.Precinct;
            while (true)
            {
                for (int layer = position.Run.FirstLayer; layer < layerEnd; layer++)
                {
                    yield return new PacketAddress(position.Run.Component, position.Run.Resolution, precinct, layer);
                }

                if (++precinct == position.Run.PrecinctCount)
                {
                    break;
                }

                PrecinctPosition following = this.Position(position.Run, precinct);
                if (next.Count > 0 && following.CompareTo(next.Min) > 0)
                {
                    next.Add(following);
                    break;
                }
            }
        }
    }

    private PrecinctPosition Position(ResolutionRun run, int precinct)
    {
        PrecinctPartition precincts = this.tile.Components[run.Component].Resolutions[run.Resolution].Precincts;
        return new PrecinctPosition(precincts.ReferenceY(precinct), precincts.ReferenceX(precinct), run, precinct);
    }

    /// <summary>One resolution level of one component, with the layers a volume sends for each of its precincts.</summary>
    private readonly struct ResolutionRun
    {
        public ResolutionRun(int component, int resolution, int firstLayer, int precinctCount)
        {
            this.Component = component;
            this.Resolution = resolution;
            this.FirstLayer = firstLayer;
            this.PrecinctCount = precinctCount;
        }

        public int Component { get; }

        public int Resolution { get; }

        public int FirstLayer { get; }

        public int PrecinctCount { get; }
    }

    private readonly struct PrecinctPosition : IComparable<PrecinctPosition>
    {
        public PrecinctPosition(long y, long x, ResolutionRun run, int precinct)
        {
            this.Y = y;
            this.X = x;
            this.Run = run;
            this.Precinct = precinct;
        }

        public long Y { get; }

        public long X { get; }

        public ResolutionRun Run { get; }

        public int Precinct { get; }

        public int CompareTo(PrecinctPosition other)
        {
            int order = this.Y.CompareTo(other.Y);
            if (order == 0)
            {
                order = this.X.CompareTo(other.X);
            }

            if (order == 0)
            {
                order = this.Run.Component.CompareTo(other.Run.Component);
            }

            if (order == 0)
            {
                order = this.Run.Resolution.CompareTo(other.Run.Resolution);
            }

            return order == 0 ? this.Precinct.CompareTo(other.Precinct) : order;
        }
    }
}

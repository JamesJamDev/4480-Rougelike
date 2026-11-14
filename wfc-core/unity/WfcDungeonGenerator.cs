using System.Threading;
using System.Threading.Tasks;
using SealedGod.Wfc.Generation;

namespace SealedGod.Wfc.Integration
{
    public sealed class WfcDungeonGenerator
    {
        private readonly CourseGenerator generator;

        public TileSetModel Model { get; }

        public WfcDungeonGenerator()
        {
            Model = TileSetLoader.LoadRoomConnections();
            generator = new CourseGenerator(new WfcSolver(Model.Registry, Model.Rules), Model);
        }

        public DungeonSettings CreateSettings(uint seed, bool includeHazards = false)
        {
            return new DungeonSettings(
                seed: seed,
                includeHazards: includeHazards,
                boundaryTileId: Model.BoundaryTileId);
        }

        public Task<CourseGenerationResult> GenerateAsync(DungeonSettings settings,
            int maxAttempts = 50, CancellationToken cancellationToken = default)
        {
            return Task.Run(
                () => generator.Generate(settings, GenerationMode.RoomConnected, maxAttempts, cancellationToken),
                cancellationToken);
        }
    }
}

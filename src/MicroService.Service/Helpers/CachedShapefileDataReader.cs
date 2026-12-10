using MicroService.Service.Models;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Features;
using System;
using System.Collections.Generic;

namespace MicroService.Service.Helpers
{
    public interface IShapefileDataReaderService
    {
        ShapefileProperties ShapeHeader { get; }

        ShapeDatabaseProperties DbaseHeader { get; }

        IReadOnlyCollection<Feature> GetFeatures();
    }

    public sealed class CachedShapefileDataReader : IShapefileDataReaderService
    {
        private readonly IMemoryCache _cache;

        public ShapefileProperties ShapeHeader { get; }

        public ShapeDatabaseProperties DbaseHeader { get; }

        public string ShapeKey { get; }

        public string FilePath { get; }

        public CachedShapefileDataReader(IMemoryCache memoryCache, string shapeProperties, string fileName)
        {
            _cache = memoryCache;
            ShapeKey = shapeProperties;
            FilePath = fileName;
            (ShapeHeader, DbaseHeader) = ShapefileSource.ReadMetadata(fileName);
        }

        public IReadOnlyCollection<Feature> GetFeatures() =>
            _cache.GetOrCreate(ShapeKey, cacheEntry =>
            {
                var features = ShapefileSource.ReadFeatures(FilePath);

                cacheEntry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(3);

                return features;
            }) ?? [];
    }
}

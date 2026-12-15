using System;
using System.Collections.Generic;
using System.IO;

namespace SeoulDrive
{
    // Readers only own a stream until the compressed bytes have been read.
    // Never share a seek position, or hold the pool lock across disk I/O.
    internal sealed class SceneryFiles : IDisposable
    {
        readonly int capacity;
        readonly List<(string path, FileStream file)> idle = new List<(string, FileStream)>();
        bool closed;

        internal SceneryFiles(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }

            this.capacity = capacity;
        }

        internal int Retained
        {
            get
            {
                lock (idle)
                {
                    return idle.Count;
                }
            }
        }

        internal static void ReadFully(Stream file, byte[] buffer, int count)
        {
            int total = 0;

            while (total < count)
            {
                int size = file.Read(buffer, total, count - total);

                if (size == 0)
                {
                    throw new EndOfStreamException("지도 파일이 잘렸습니다.");
                }

                total += size;
            }
        }

        FileStream Acquire(string path)
        {
            lock (idle)
            {
                if (closed)
                {
                    throw new ObjectDisposedException(nameof(SceneryFiles));
                }

                for (int i = idle.Count - 1; i >= 0; i--)
                {
                    var candidate = idle[i];

                    if (candidate.path == path)
                    {
                        idle.RemoveAt(i);

                        return candidate.file;
                    }
                }
            }

            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        void Release(string path, FileStream stream)
        {
            FileStream retire = null;

            lock (idle)
            {
                if (closed)
                {
                    retire = stream;
                }
                else
                {
                    if (idle.Count == capacity)
                    {
                        retire = idle[0].file;
                        idle.RemoveAt(0);
                    }

                    idle.Add((path, stream));
                }
            }

            retire?.Dispose();
        }

        internal void Read(SceneryPage page, byte[] compressed)
        {
            var stream = Acquire(page.source);

            try
            {
                stream.Position = page.offset;
                ReadFully(stream, compressed, page.compressed);
            }
            catch
            {
                stream.Dispose();

                throw;
            }

            Release(page.source, stream);

            if (SurfaceTiles.Checksum(compressed, page.compressed) != page.checksum)
            {
                throw new InvalidDataException($"지도 블록 검사값 오류 {page.name}");
            }
        }

        public void Dispose()
        {
            lock (idle)
            {
                closed = true;

                foreach (var item in idle)
                {
                    item.file.Dispose();
                }

                idle.Clear();
            }
        }
    }
}

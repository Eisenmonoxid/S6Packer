using System;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace S6Packer.Source
{
	public enum ArchiveOperation
	{
		Extract,
		Pack
	}
	public record ArchiveCommand(ArchiveOperation Operation, string ArchivePath, string FolderPath, CompressionLevel Level, bool UseConcurrency);

	public static class Utility
	{
		public static string SanitizePath(string Base, string Result) => Result.Replace(Base, "").Replace("/", "\\").TrimStart('\\').ToLower();
		
		public static UInt64 GetLastWriteTimeFromFileOrDirectory(string FileOrDirectoryPath)
		{
			Func<string, DateTime> GetWriteTime = File.Exists(FileOrDirectoryPath) ? File.GetLastWriteTimeUtc : Directory.GetLastWriteTimeUtc;
			try
			{
				return BBADataEntry.GetTimeStamp(GetWriteTime(FileOrDirectoryPath));
			}
			catch
			{
				return 0;
			}
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ref readonly T Parse<T>(ReadOnlySpan<byte> Buffer) where T : unmanaged => ref MemoryMarshal.AsRef<T>(Buffer);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int GetSerializedSize<T>() where T : unmanaged => Unsafe.SizeOf<T>();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static Span<byte> Serialize<T>(in T Struct, int Size = 0) where T : unmanaged
		{
			byte[] Buffer = new byte[Size == 0 ? GetSerializedSize<T>() : Size];
			MemoryMarshal.Write(Buffer, in Struct);
			return Buffer.AsSpan();
		}

		public static UInt32 GetCRC32OfData(ReadOnlySpan<byte> Data1, ReadOnlySpan<byte> Data2 = default)
		{
			Crc32 CRC = new();
			CRC.Append(Data1);

			if (!Data2.IsEmpty)
			{
				CRC.Append(Data2);
			}

			return CRC.GetCurrentHashAsUInt32();
		}

        public static readonly string[] Extensions = [".bba", ".s6map", ".s6xmap", ".s6savegame", ".s6xsavegame"];
		public static bool IsArchiveFile(string FullPath) => Extensions.Any(Extension => FullPath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase));
		public static ArchiveCommand ParseCommandLineArgs(string[] args)
		{
			string FirstElement = args[0];
			string SecondElement = args[1];

			CompressionLevel Level = CompressionLevel.SmallestSize;
			bool UseConcurrency = !args.Any(Element => Element.Contains("--no-parallel"));

			string Compression = args.FirstOrDefault(Element => Element.StartsWith("--CompressionLevel:"));
			if (Compression != default)
			{
				try
				{
					Level = (CompressionLevel)Convert.ToUInt32(Compression.Replace("--CompressionLevel:", ""));
				}
				catch (Exception ex)
				{
					Console.WriteLine("[ERROR] Could not parse CompressionLevel! \n[ERROR] Given: " + Compression + ". \n[ERROR] Message: " + ex.ToString());
				}
			}

			bool FirstIsArchive = IsArchiveFile(FirstElement);
			bool SecondIsArchive = IsArchiveFile(SecondElement);

			if (FirstIsArchive == SecondIsArchive)
			{
				throw new ArgumentException("Exactly one argument must be an archive.");
			}

			if (FirstIsArchive)
			{
				if (!File.Exists(FirstElement))
				{
					throw new FileNotFoundException("Archive not found.", FirstElement);
				}

				try
				{
					Directory.CreateDirectory(SecondElement);
				}
				catch
				{
					throw;
				}

				return new(ArchiveOperation.Extract, Path.GetFullPath(FirstElement), Path.GetFullPath(SecondElement), Level, UseConcurrency);
			}
			else
			{
				if (!Directory.Exists(FirstElement))
				{
					throw new DirectoryNotFoundException($"Folder not found: {FirstElement}");
				}

				return new(ArchiveOperation.Pack, Path.GetFullPath(SecondElement), Path.GetFullPath(FirstElement), Level, UseConcurrency);
			}
		}
    }
}

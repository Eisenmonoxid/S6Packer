using System;
using System.Collections.Generic;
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
	public record ArchiveCommand(ArchiveOperation Operation, string ArchivePath, string FolderPath, CompressionLevel Level);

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

		public static UInt32 GetCRC32OfData(ReadOnlySpan<byte> Data)
		{
			Crc32 CRC = new();
			CRC.Append(Data);
			return CRC.GetCurrentHashAsUInt32();
		}

		public static UInt32 GetCombinedCRC32OfData(ReadOnlySpan<byte> Data1, ReadOnlySpan<byte> Data2)
		{
			Crc32 CRC = new();
			CRC.Append(Data1);
			CRC.Append(Data2);
			return CRC.GetCurrentHashAsUInt32();
		}

        public static readonly string[] Extensions = [".bba", ".s6map", ".s6xmap", ".s6savegame", ".s6xsavegame"];
		public static bool IsArchiveFile(string FullPath) => Extensions.Any(Extension => FullPath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase));
		public static ArchiveCommand ParseCommandLineArgs(string[] args)
		{
			string FirstElement = args[0];
			string SecondElement = args[1];
			CompressionLevel Level = CompressionLevel.SmallestSize;
			
			if (args.Length > 2 && args[2].StartsWith("--CompressionLevel:"))
			{
				try
				{
					Level = (CompressionLevel)Convert.ToUInt32(args[2].Replace("--CompressionLevel:", ""));
				}
				catch (Exception ex)
				{
					Console.WriteLine("[ERROR] Could not parse CompressionLevel! \n[ERROR] Given: " + args[2] + ". \n[ERROR] Message: " + ex.ToString());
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

				if (!Directory.Exists(SecondElement))
				{
					throw new DirectoryNotFoundException($"Folder not found: {SecondElement}");
				}

				return new(ArchiveOperation.Extract, Path.GetFullPath(FirstElement), Path.GetFullPath(SecondElement), Level);
			}
			else
			{
				if (!Directory.Exists(FirstElement))
				{
					throw new DirectoryNotFoundException($"Folder not found: {FirstElement}");
				}

				return new(ArchiveOperation.Pack, Path.GetFullPath(SecondElement), Path.GetFullPath(FirstElement), Level);
			}
		}
    }
}

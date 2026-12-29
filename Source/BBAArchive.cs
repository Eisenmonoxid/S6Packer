using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace S6Packer.Source
{
	internal class BBAArchiveFile
    {
		private readonly bool IsArchiveFileOrMap;
		private readonly BBAHeader GlobalHeader;
		private readonly BBADirectoryHeader GlobalDirectoryHeader;
		private readonly BBADirectory GlobalDirectory;
		private readonly BBADataEntry[] GlobalFileData;
		private readonly BBAFileHashTable GlobalHashTable;
		private readonly FileStream ArchiveStream;
		private readonly CompressionLevel Level = CompressionLevel.SmallestSize;
		private readonly BinaryReader GlobalArchiveReader;
		private readonly bool UseConcurrency;
		private readonly string ArchiveOutputDirectoryPath;
		public void LinkHashTableEntriesToDataEntries() => GlobalHashTable.LinkHashTableEntriesToDataEntries(GlobalFileData.AsSpan());

		public BBAArchiveFile(FileStream Archive, bool ArchiveFileOrMap, string ArchiveOutputDirectory, bool Concurrency = true)
		{
			ArchiveOutputDirectoryPath = ArchiveOutputDirectory;
			UseConcurrency = Concurrency;
			ArchiveStream = Archive;
			IsArchiveFileOrMap = ArchiveFileOrMap;

			GlobalArchiveReader = new(ArchiveStream);
			ArchiveStream.Seek(GetDataStartOffset(GlobalArchiveReader), SeekOrigin.Begin);

			GlobalHeader = new BBAHeader(GlobalArchiveReader.ReadBytes(BBAHeader.Size));

			Span<byte> DirectoryHeader = GlobalArchiveReader.ReadBytes(BBADirectoryHeader.Size);
			Crypt.Decrypt(DirectoryHeader, GlobalHeader.GetDefinition().EncryptionID);
			GlobalDirectoryHeader = new BBADirectoryHeader(DirectoryHeader);

			GlobalArchiveReader.BaseStream.Position = GlobalDirectoryHeader.GetDefinition().Offset;
			Span<byte> FileDictionary = GlobalArchiveReader.ReadBytes((int)GlobalDirectoryHeader.GetDefinition().Length);
			Crypt.Decrypt(FileDictionary, GlobalDirectoryHeader.GetDefinition().EncryptionID);

			ref CompressedHeaderDefinition CompressedHeader = ref new BBACompression(FileDictionary).GetDefinition();
			ReadOnlySpan<byte> DecompressedHeader = BBACompression.Decompress(FileDictionary[BBACompression.Size..].ToArray(), (int)CompressedHeader.DecompressedSize);
			GlobalDirectory = new BBADirectory(DecompressedHeader);

			uint AmountOfFiles = GlobalDirectory.GetDefinition().NumberOfFiles;
			ReadOnlySpan<byte> DataEntriesSpan = DecompressedHeader[(int)(GlobalDirectory.GetDefinition().OffsetFileEntries + 4)..];
			GlobalFileData = ParseDataEntriesFromHeader(DataEntriesSpan, AmountOfFiles);

			ReadOnlySpan<byte> HashTableEntriesSpan = DecompressedHeader[(int)GlobalDirectory.GetDefinition().OffsetFileHashtable..];
			uint AmountOfHashTableEntries = MemoryMarshal.Read<uint>(HashTableEntriesSpan[..4]);

			GlobalHashTable = new BBAFileHashTable(AmountOfHashTableEntries);
			GlobalHashTable.ParseHashTableFromHeader(HashTableEntriesSpan[4..]);

			Console.WriteLine($"[INFO] Loaded Archive with {AmountOfFiles} files and {AmountOfHashTableEntries} HashTable entries.");
		}

		public BBAArchiveFile(FileStream Archive, string FolderPath, string FileExtension, 
			CompressionLevel CompressionLevel = CompressionLevel.SmallestSize, bool Concurrency = true)
		{
			UseConcurrency = Concurrency;
			ArchiveStream = Archive;
			ArchiveStream.Seek(0, SeekOrigin.Begin);

			IsArchiveFileOrMap = FileExtension == ".bba";
			Level = CompressionLevel;

			DirEntry Root = TreeReader.ReadRootFolder(FolderPath);
			List<DirEntry> Entries = TreeReader.BuildLinearList(Root);

			GlobalFileData = new BBADataEntry[Entries.Count];

			uint HashTableSize = BBAFileHashTable.CalculateHashTableSize((uint)Entries.Count);
			GlobalHashTable = new BBAFileHashTable(HashTableSize);

            CalculateDirectoryOffsets(Entries, FolderPath);
			PackFolderFilesIntoArchiveFile(Entries, FolderPath);
			FinalizeArchiveFile();
		}

		private static UInt32 GetDataStartOffset(BinaryReader Reader)
		{
			byte[] ID = [0x52, 0x47, 0x4D, 0x48];
			byte[] Buffer = new byte[ID.Length];

			Reader.BaseStream.Seek(0, SeekOrigin.Begin);
			Reader.ReadExactly(Buffer);
			
			if (!ID.SequenceEqual(Buffer))
			{
				return 0x0;
			}

			Reader.BaseStream.Seek(0x8, SeekOrigin.Begin);
			UInt32 Offset = Reader.ReadUInt32();
			Reader.BaseStream.Seek(Offset, SeekOrigin.Begin);
			
			byte Element = Reader.ReadByte();
			return Element == 0x0 ? Offset + 0x1 : Offset;
		}

		private static BBADataEntry[] ParseDataEntriesFromHeader(ReadOnlySpan<byte> Data, uint AmountOfFiles)
		{
			BBADataEntry[] Entries = new BBADataEntry[AmountOfFiles];
			int FileEntryOffset = 0;
			for (uint i = 0; i < AmountOfFiles; i++)
			{
				BBADataEntry Element = new(Data[FileEntryOffset..]);
				Entries[i] = Element;
				FileEntryOffset += (int)BBADataEntry.GetPaddedSize(Element.GetDefinition().FileNameLength);
			}

			return Entries;
		}

		public void UnpackAllDataEntriesFromArchive()
		{
			if (UseConcurrency)
			{
				Parallel.ForEach(GlobalFileData, UnpackAllDataEntriesFromArchive);
			}
			else
			{
				foreach (var Element in GlobalFileData)
				{
					UnpackAllDataEntriesFromArchive(Element);
				}
			}

			Console.WriteLine("\n[INFO] All files extracted to: " + ArchiveOutputDirectoryPath);
		}

		public void UnpackAllDataEntriesFromArchive(BBADataEntry Element)
		{
			ref BBADataEntryDefinition Definition = ref Element.GetDefinition();
			string OutputPath = Path.Combine(ArchiveOutputDirectoryPath, Element.FileName).Replace('\\', Path.DirectorySeparatorChar);

			if (Definition.FileType == (uint)BBADataEntry.BBAArchiveFileType.Directory)
			{
				try
				{
					Directory.CreateDirectory(OutputPath);
				}
				catch (Exception ex)
				{
					Console.WriteLine("[ERROR] Could not create directory: " + OutputPath + ": " + ex.Message);
					return;
				}
			}
			else
			{
				SafeFileHandle Handle;
				try
				{
					Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
					Handle = File.OpenHandle(OutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
				}
				catch (Exception ex)
				{
					Console.WriteLine("[ERROR] Could not open file for writing: " + OutputPath + ": " + ex.Message);
					return;
				}
				
				if (Definition.CompressedFileSize != 0 || Definition.DecompressedFileSize != 0)
				{
					Span<byte> Data = ReadDataEntryFromArchive(Element);
					RandomAccess.Write(Handle, Data, 0x0);
					RandomAccess.SetLength(Handle, Data.Length);
				}

				Handle.Close();

				new FileInfo(OutputPath)
				{
					LastWriteTimeUtc = Definition.TimeStamp == 0
						? DateTime.UtcNow : BBADataEntry.GetDateTimeFromTimeStamp(Definition.TimeStamp)
				};

				string Output = "[" + ((BBADataEntry.BBAArchiveFileType)Definition.FileType).ToString()  + "]";
				Console.WriteLine(Output + " Extracted File: " + Element.FileName);
			}
		}

		private static void CalculateDirectoryOffsets(List<DirEntry> Entries, string FolderPath)
		{
			uint DirectoryOffset = 0;
			foreach (var Element in Entries)
			{
				Element.DirOffset = (int)DirectoryOffset;
				string SanitizedPath = Utility.SanitizePath(FolderPath.ToLower(), Path.Combine(FolderPath, Element.Path).ToLower());
				DirectoryOffset += BBADataEntry.GetPaddedSizeByName(SanitizedPath);
			}
		}

		private ArraySegment<byte> AddCompressedDataFileToStream(ReadOnlySpan<byte> Data, ref BBADataEntryDefinition Definition)
		{
			const int Offset = sizeof(uint) * 2;
			using MemoryStream CompressedFileStream = new(Data.Length);
			CompressedFileStream.Position = Offset;

			BBACompression.CompressWithStream(Data, CompressedFileStream, Level);
			int CompressedSize = checked((int)CompressedFileStream.Length);
			Definition.CompressedFileSize = checked((uint)CompressedSize);

			Span<byte> Buffer = CompressedFileStream.GetBuffer();
			Span<byte> CompressedData = Buffer[Offset..CompressedSize];

			byte[] FileHeader = WriteFileHeader(ref Definition, CompressedData[..Offset]);
			Definition.CompressedCRC32 = Utility.GetCRC32OfData(FileHeader, CompressedData);
			FileHeader.CopyTo(Buffer);

			return new(CompressedFileStream.GetBuffer(), 0, CompressedSize);
		}

		private PackedEntry CreateBBADataEntryWrapper(string FolderPath, DirEntry Element, uint Index)
		{
			byte[] Data;
			BBADataEntry Entry;

			string ElementPath = Path.Combine(FolderPath, Element.Path);
			if (!File.Exists(ElementPath) && Directory.Exists(ElementPath))
			{
				Entry = CreateBBADataEntryForDirectory(FolderPath, ElementPath);
				AddToFileData(Entry, Index, Element);
				return new(Entry, null);
			}

			try
			{
				Data = File.ReadAllBytes(ElementPath);
			}
			catch (Exception ex)
			{
				Console.WriteLine("[ERROR] File " + ElementPath + " could not be opened! " + ex.Message);
				return new(null, null);
			}

			Entry = CreateBBADataEntry(Data, FolderPath, ElementPath);
			AddToFileData(Entry, Index, Element);

			ref BBADataEntryDefinition Definition = ref Entry.GetDefinition();
			if (Definition.FileType == (uint)BBADataEntry.BBAArchiveFileType.Compressed)
			{
				Data = [.. AddCompressedDataFileToStream(Data, ref Definition)];
				return new(Entry, Data);
			}
			else
			{
				Definition.CompressedFileSize = Definition.DecompressedFileSize;
				Definition.CompressedCRC32 = Definition.DecompressedCRC32;
				return new(Entry, Data);
			}
		}

		public record struct PackedEntry(BBADataEntry DataEntry, byte[] Data);
		public void PackFolderFilesIntoArchiveFile(List<DirEntry> Entries, string FolderPath)
        {
			uint FileOffset = (uint)(BBAHeader.Size + BBADirectoryHeader.Size);
			PackedEntry[] PackedEntries = new PackedEntry[Entries.Count];
			SafeFileHandle ArchiveFileHandle = ArchiveStream.SafeFileHandle;

			if (UseConcurrency)
			{
				Parallel.For(0, Entries.Count, Index => PackedEntries[Index] = CreateBBADataEntryWrapper(FolderPath, Entries[Index], (uint)Index));
			}
			else
			{
				for (int Index = 0; Index < Entries.Count; Index++)
				{
					PackedEntries[Index] = CreateBBADataEntryWrapper(FolderPath, Entries[Index], (uint)Index);
				}
			}

			foreach (PackedEntry Entry in PackedEntries)
			{
				ref BBADataEntryDefinition Definition = ref Entry.DataEntry.GetDefinition();
				if (Definition.FileType != (uint)BBADataEntry.BBAArchiveFileType.Directory)
				{
					Definition.FileOffset = FileOffset;
					FileOffset += Definition.CompressedFileSize;
				}
			}

			if (UseConcurrency)
			{
				Parallel.ForEach(PackedEntries, Entry =>
				{
					ref BBADataEntryDefinition Definition = ref Entry.DataEntry.GetDefinition();
					RandomAccess.Write(ArchiveFileHandle, Entry.Data, Definition.FileOffset);
				});
			}
			else
			{
				foreach (var Entry in PackedEntries)
				{
					ref BBADataEntryDefinition Definition = ref Entry.DataEntry.GetDefinition();
					RandomAccess.Write(ArchiveFileHandle, Entry.Data, Definition.FileOffset);
				}
			}
        }

		private void AddToFileData(BBADataEntry Entry, uint Offset, DirEntry Element)
		{
			ref BBADataEntryDefinition Definition = ref Entry.GetDefinition();
			Definition.FirstChild = Element.FirstChild?.DirOffset ?? -1;
			Definition.NextSibling = Element.NextSibling?.DirOffset ?? -1;
			GlobalFileData[Offset] = Entry;
		}

		private static byte[] WriteFileHeader(ref BBADataEntryDefinition Definition, ReadOnlySpan<byte> Data)
		{
			int USize = sizeof(UInt32);
			ref uint EntryDefinition = ref Unsafe.As<BBADataEntryDefinition, uint>(ref Definition);

			BBAArchiveFileHeaderDefinition FileHeader = new()
			{
				CompressedSize = Definition.CompressedFileSize - 8,
				DecompressedSize = Definition.DecompressedFileSize
			};

			Span<uint> Entry = MemoryMarshal.CreateSpan(ref EntryDefinition, USize);
			Span<BBAArchiveFileHeaderDefinition> FileHeaderDef = MemoryMarshal.CreateSpan(ref FileHeader, 1);
            Span<UInt32> Header = MemoryMarshal.Cast<BBAArchiveFileHeaderDefinition, UInt32>(FileHeaderDef);

			Header[2] = BinaryPrimitives.ReadUInt32LittleEndian(Data[.. USize]);
			Header[3] = BinaryPrimitives.ReadUInt32LittleEndian(Data[USize .. (USize * 2)]);

			Crypt.EncryptFileHeader(Header, Entry);
			return MemoryMarshal.AsBytes(Header).ToArray();
		}

		private static BBADataEntry CreateBBADataEntry(ReadOnlySpan<byte> Data, string FolderPath, string ElementPath)
		{
			UInt32 Value = Utility.GetCRC32OfData(Data);
			string SanitizedPath = Utility.SanitizePath(FolderPath.ToLower(), ElementPath.ToLower());

			BBADataEntry DataEntry = new(SanitizedPath);
			ref BBADataEntryDefinition Definition = ref DataEntry.GetDefinition();

			Definition.TimeStamp = Utility.GetLastWriteTimeFromFileOrDirectory(ElementPath);
			Definition.DecompressedFileSize = (uint)Data.Length;
			Definition.DecompressedCRC32 = Value;
			Definition.CompressedFileSize = Definition.DecompressedFileSize;
			Definition.CompressedCRC32 = Definition.DecompressedCRC32;
			Definition.FileOffset = 0;
			Definition.FileType = BBADataEntry.IsCompressed(Path.GetExtension(ElementPath)) 
				? (uint)BBADataEntry.BBAArchiveFileType.Compressed : (uint)BBADataEntry.BBAArchiveFileType.None;
			Definition.FileNameLength = (uint)SanitizedPath.Length;
			Definition.FileNameOffset = (uint)(SanitizedPath.LastIndexOf('\\') + 1);

			return DataEntry;
        }

		private static BBADataEntry CreateBBADataEntryForDirectory(string FolderPath, string ElementPath)
		{
			string SanitizedPath = Utility.SanitizePath(FolderPath.ToLower(), ElementPath.ToLower());

			BBADataEntry DataEntry = new(SanitizedPath);
			ref BBADataEntryDefinition Definition = ref DataEntry.GetDefinition();

			Definition.TimeStamp = Utility.GetLastWriteTimeFromFileOrDirectory(ElementPath);
			Definition.DecompressedFileSize = 0;
			Definition.DecompressedCRC32 = 0;
			Definition.CompressedFileSize = 0;
			Definition.CompressedCRC32 = 0;
			Definition.FileOffset = 0;
			Definition.FileType = (uint)BBADataEntry.BBAArchiveFileType.Directory;
			Definition.FileNameLength = (uint)SanitizedPath.Length;
			Definition.FileNameOffset = (uint)(SanitizedPath.LastIndexOf('\\') + 1);

			return DataEntry;
        }

		private Span<byte> ReadDataEntryFromArchive(BBADataEntry DataEntry)
		{
			ref BBADataEntryDefinition Definition = ref DataEntry.GetDefinition();

			int Size = (int)Definition.CompressedFileSize;
			if (Size == 0)
			{
				Size = (int)Definition.DecompressedFileSize;
			}

			byte[] Data = new byte[Size];
			RandomAccess.Read(ArchiveStream.SafeFileHandle, Data, Definition.FileOffset);

			if (Definition.FileType == (uint)BBADataEntry.BBAArchiveFileType.Compressed)
			{
				const int HeaderSize = sizeof(UInt32) * 2;
				int FileHeaderSize = Utility.GetSerializedSize<BBAArchiveFileHeaderDefinition>();
				return DecompressDataEntryFromArchive(ref Definition, Data.AsSpan()[.. FileHeaderSize], Data.AsSpan()[HeaderSize ..].ToArray());
			}
			else if (Definition.FileType == (uint)BBADataEntry.BBAArchiveFileType.ChunkedCompressed)
			{
				return DecompressChunkedDataEntryFromArchive(ref Definition, Data).AsSpan();
			}
			else
			{
				return Data.AsSpan();
			}
		}

		private static ArraySegment<byte> DecompressChunkedDataEntryFromArchive(ref BBADataEntryDefinition Definition, byte[] Data)
		{
			using MemoryStream Memory = new((int)Definition.DecompressedFileSize);

			int Offset = 0;
			while (Offset < Data.Length)
			{
				uint EncodedChunkSize = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(Offset, sizeof(uint)));
				Offset += sizeof(uint);
				byte[] EncodedChunk = Data.AsSpan(Offset, (int)EncodedChunkSize).ToArray();
				Offset += (int)EncodedChunkSize;

				Span<uint> Header = MemoryMarshal.Cast<byte, uint>(EncodedChunk.AsSpan(0, sizeof(uint) * 4));
				Crypt.DecryptChunkHeader(Header);

				uint CompressedChunkSize = Header[0];
				uint DecompressedChunkSize = Header[1];
				
				Span<byte> DecompressedChunk = BBACompression.Decompress(EncodedChunk.AsSpan(sizeof(uint) * 2, 
					(int)CompressedChunkSize).ToArray(), (int)DecompressedChunkSize).AsSpan();
				Memory.Write(DecompressedChunk);
			}

			return new ArraySegment<byte>(Memory.GetBuffer(), 0, checked((int)Memory.Length));
		}

		private static Span<byte> DecompressDataEntryFromArchive(ref BBADataEntryDefinition Definition, Span<byte> CurrentFileHeader, byte[] Source)
		{
			const int USize = sizeof(UInt32);
			Span<uint> Data = MemoryMarshal.Cast<byte, uint>(CurrentFileHeader);
			Span<uint> Entry = MemoryMarshal.CreateSpan(ref Unsafe.As<BBADataEntryDefinition, uint>(ref Definition), USize);

			Crypt.DecryptFileHeader(Data, Entry);
			
			BinaryPrimitives.WriteUInt32LittleEndian(Source.AsSpan()[.. USize], Data[2]);
			BinaryPrimitives.WriteUInt32LittleEndian(Source.AsSpan()[USize .. (USize * 2)], Data[3]);

			return BBACompression.Decompress(Source, (int)Definition.DecompressedFileSize).AsSpan();
		}

		private Span<byte> GetSerializedFileData()
		{
			using MemoryStream Memory = new();
			using BinaryWriter Writer = new(Memory);

			foreach (var Element in GlobalFileData)
			{
				Writer.Write(Element.Serialize());
			}

			return new ArraySegment<byte>(Memory.GetBuffer(), 0, checked((int)Memory.Length));
		}
	
		private Span<byte> GetDecompressedHeaderData(bool IsBBAFile, ReadOnlySpan<byte> SerializedFileData, ReadOnlySpan<byte> SerializedHashTableData)
		{
			using MemoryStream Memory = new();
			using BinaryWriter Writer = new(Memory);

			Writer.BaseStream.Seek(BBADirectory.Size, SeekOrigin.Begin);
			Writer.Write(SerializedFileData);

			uint HashTableOffset = (uint)Writer.BaseStream.Position;
			Writer.Write(SerializedHashTableData.Length / Utility.GetSerializedSize<BBAArchiveHashTableEntryDefinition>());
			Writer.Write(SerializedHashTableData);

			BBADirectory Directory = new(IsBBAFile, HashTableOffset, (uint)GlobalFileData.Length);
			Writer.BaseStream.Seek(0, SeekOrigin.Begin);
			Writer.Write(Directory.Serialize());

			return new ArraySegment<byte>(Memory.GetBuffer(), 0, checked((int)Memory.Length));
		}

		private static byte[] GetEncryptedFileDictionary(bool IsBBAFile, byte[] CompressedHeaderBytes, Span<byte> CompressedHeaderData)
		{
			byte[] FileDictionary = [..CompressedHeaderBytes, ..CompressedHeaderData];

			int Length = FileDictionary.Length;
			int Padding = Length % 4;
			if (Padding != 0)
			{
				Padding = 4 - Padding;
			}

			Array.Resize(ref FileDictionary, Length + Padding);
			Crypt.Encrypt(FileDictionary, IsBBAFile ? Crypt.S6_BBA_CRYPTID : Crypt.S6_MAP_CRYPTID);

			return FileDictionary;
		}

		private void FinalizeArchiveFile()
		{
			Span<byte> SerializedHashTableData = GlobalHashTable.SerializeHashTable(GlobalFileData);
			Span<byte> SerializedFileData = GetSerializedFileData();
			Span<byte> DecompressedHeaderData = GetDecompressedHeaderData(IsArchiveFileOrMap, SerializedFileData, SerializedHashTableData);
			Span<byte> CompressedHeaderData = BBACompression.Compress(DecompressedHeaderData, Level).AsSpan();

			CompressedHeaderDefinition CompressedHeader = new()
			{
				DecompressedSize = (uint)DecompressedHeaderData.Length,
				CompressedSize = (uint)CompressedHeaderData.Length,
			};

			byte[] CompressedHeaderBytes = new byte[BBACompression.Size];
			MemoryMarshal.Write(CompressedHeaderBytes, in CompressedHeader);
			Span<byte> FileDictionaryData = GetEncryptedFileDictionary(IsArchiveFileOrMap, CompressedHeaderBytes, CompressedHeaderData);
			uint CRC32 = Utility.GetCRC32OfData(FileDictionaryData);

			UInt32 Offset = (uint)ArchiveStream.Length;
			BBADirectoryHeader DirectoryHeader = new(IsArchiveFileOrMap, Offset, (uint)FileDictionaryData.Length, CRC32);

			BBAHeader Header = new();
			ReadOnlySpan<byte> HeaderData = Header.Serialize();

			Span<byte> SerializedDirectoryHeader = DirectoryHeader.Serialize();
			Crypt.Encrypt(SerializedDirectoryHeader, Header.GetDefinition().EncryptionID);

			SafeFileHandle Handle = ArchiveStream.SafeFileHandle;
			RandomAccess.Write(Handle, Header.Serialize(), 0x0);
			RandomAccess.Write(Handle, SerializedDirectoryHeader, HeaderData.Length);
			RandomAccess.Write(Handle, FileDictionaryData, Offset);

			ArchiveStream.Flush();
		}

		private BBADataEntry GetDataEntryByName(string FileName) => GlobalFileData.FirstOrDefault(Name => Name.FileName == FileName);
		public ReadOnlySpan<byte> GetFileDataByDataEntryName(string FileName)
		{
			BBADataEntry DataEntry = GetDataEntryByName(FileName);
			if (DataEntry == default)
			{
				return null;
			}

			return ReadDataEntryFromArchive(DataEntry);
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace S6Packer.Source
{
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public unsafe struct BBADataEntryDefinition
	{
		public UInt64 TimeStamp;
		public UInt32 DecompressedFileSize;
		public UInt32 DecompressedCRC32;
		public UInt32 FileType;
		public fixed byte Null1[4];
		public UInt32 FileOffset;
		public fixed byte Null2[4];
		public UInt32 CompressedFileSize;
		public UInt32 CompressedCRC32;
		public fixed byte Null3[8];
		public UInt32 FileNameLength;
		public UInt32 FileNameOffset;
		public Int32 FirstChild;
		public Int32 NextSibling;
		// string FileName follows (dynamic length)
	}

	internal class BBADataEntry
	{
		public enum BBAArchiveFileType
		{
			None = 0,
			Compressed = 1,
			ChunkedCompressed = 2,
			Directory = 256
		}

		private static readonly HashSet<string> CompressedFileTypes = ["anm", "bak", "bin", "bmp", "cs", "dds", "dff", "fx", 
			"ini", "lua", "pub", "spt", "ttf", "txt", "uva", "xml"];
        public static bool IsCompressed(string Extension) => CompressedFileTypes.Contains(Extension.TrimStart('.').ToLowerInvariant());

		private BBADataEntryDefinition Definition;
		public ref BBADataEntryDefinition GetDefinition() => ref Definition;
		public static readonly int Size = Utility.GetSerializedSize<BBADataEntryDefinition>();

		public readonly string FileName;
		public static UInt64 GetTimeStamp(DateTime Date) => unchecked((UInt64)Date.ToFileTimeUtc());
		public static DateTime GetDateTimeFromTimeStamp(UInt64 TimeStamp) => DateTime.FromFileTimeUtc(unchecked((Int64)TimeStamp));
		public static uint GetPaddedSizeByName(string Name) => GetPaddedSize((uint)Name.Length);
		public static uint GetPaddedSize(uint Length) => (uint)(Size + Length + (4 - (Length % 4)));

		public BBADataEntry(ReadOnlySpan<byte> Data)
		{
			Definition = Utility.Parse<BBADataEntryDefinition>(Data);
			FileName = Encoding.ASCII.GetString(Data[Size..(int)(Size + Definition.FileNameLength)]).TrimEnd('\0');
		}

		public BBADataEntry(string Name)
		{
			FileName = Name;
			Definition = new BBADataEntryDefinition
			{
				FirstChild = -1,
				NextSibling = -1
			};
		}

        public ReadOnlySpan<byte> Serialize()
		{
			byte[] Name = Encoding.ASCII.GetBytes(FileName);
			Span<byte> Result = Utility.Serialize(Definition, (int)GetPaddedSize(Definition.FileNameLength));
			Name.CopyTo(Result[Size..]);
			return Result;
		}
	}
}

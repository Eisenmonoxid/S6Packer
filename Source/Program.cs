using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;

namespace S6Packer.Source
{
    #if S6PACKER_STANDALONE_COMPILATION
	internal class Program
	{
        static void Main(string[] args)
		{
			Console.ForegroundColor = ConsoleColor.White;
            Console.BackgroundColor = ConsoleColor.Black;
            Console.Title = "S6Packer";
            Console.Clear();

			string Version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>().Version;
            Console.WriteLine("[INFO] S6Packer v" + Version + " - github.com/Eisenmonoxid/S6Packer");
            Console.WriteLine("[INFO] Currently running on " + RuntimeInformation.OSDescription.ToString() + " with runtime " + RuntimeInformation.FrameworkDescription);

            ArchiveCommand Command;
            try
            {
                Command = Utility.ParseCommandLineArgs(args);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Could not parse command line arguments! Aborting ...\n" + ex.Message);
                return;
            }

            Console.WriteLine("[INFO] Mode: " + Command.Operation.ToString() + " - Concurrency: " + Command.UseConcurrency.ToString() + 
                " - CompressionLevel: " + Command.Level.ToString() + ".\n");

            bool Result;
            if (Command.Operation == ArchiveOperation.Extract)
            {
                Result = Unpack(Command.ArchivePath, Command.FolderPath, Command.UseConcurrency);
            }
            else
            {
                Result = Pack(Command.ArchivePath, Command.FolderPath, Command.Level, Command.UseConcurrency);
            }

            Console.WriteLine("\n[INFO] Finished!" + (!Result ? " One or more errors occured." : " No errors occured."));
            Console.WriteLine("[INFO] Exiting ...");
            return;
		}

        static bool Pack(string ArchiveFilePath, string FolderFilePath, CompressionLevel Level, bool UseConcurrency)
        {
            Stopwatch Watch = new();
            
            string FileExtension = Path.GetExtension(ArchiveFilePath);
            if (FileExtension != ".bba" && FileExtension != ".s6map" && FileExtension != ".s6xmap")
            {
                Console.WriteLine("[ERROR] File Extension for packing must either be .bba, .s6map or .s6xmap. Given Extension was: " + FileExtension);
                return false;
            }

            FileStream Stream;
            try
            {
                Stream = File.Create(ArchiveFilePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                return false;
            }

            Console.WriteLine("[INFO] Packing folder content " + FolderFilePath + " to archive file " + Stream.Name);

            bool Result = true;
            Watch.Start();
            using (Stream)
            {
                try
                {
                    new BBAArchiveFile(Stream, FolderFilePath, FileExtension, Level, UseConcurrency);
                }
                catch (Exception ex)
                {
                    Result = false;
                    Console.WriteLine("[ERROR] " + ex.ToString());
                }
            }
            Watch.Stop();

            Console.WriteLine("[INFO] Operation took " + Watch.ElapsedMilliseconds + " ms.");
            return Result;
        }

        static bool Unpack(string ArchiveFilePath, string FolderFilePath, bool UseConcurrency)
        {
            Stopwatch Watch = new();
            BBAArchiveFile Archive;

            FileStream Stream = GetFileStream(ArchiveFilePath);
            if (Stream == null)
            {
                return false;
            }

            try
            {
                Archive = new BBAArchiveFile(Stream, true, FolderFilePath, UseConcurrency);
            }
            catch (Exception ex)
            {
                Stream.Dispose();
                Console.WriteLine(ex.Message);
                return false;
            }

            Console.WriteLine("[INFO] Unpacking archive file " + Stream.Name);

            bool Result = true;
            Watch.Start();
            using (Stream)
            {
                try
                {
                    Archive.UnpackAllDataEntriesFromArchive();
                }
                catch (Exception ex)
                {
                    Result = false;
                    Console.WriteLine("[ERROR] " + ex.ToString());
                }
            }
            Watch.Stop();

            Console.WriteLine("[INFO] Operation took " + Watch.ElapsedMilliseconds + " ms.");
			return Result;
        }

		static FileStream GetFileStream(string Filepath)
        {
            FileStream Stream;
            try
            {
                Stream = new FileStream(Filepath, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                Console.WriteLine("[ERROR] Could not open FileStream! Aborting ...");

                return null;
            }

			return Stream;
        }
	}
    #endif
}

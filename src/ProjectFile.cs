using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Xml;

namespace Proofsheet
{
    public static class ProjectFile
    {
        const int Version = 1;
        const int MaxBytes = 8 * 1024 * 1024;
        const int MaxPhotos = 500;
        const int MaxPathLength = 2048;
        static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

        [DataContract]
        sealed class Document
        {
            [DataMember(Name = "version", IsRequired = true, Order = 0)] public int Format;
            [DataMember(Name = "example", IsRequired = true, Order = 1)] public bool Example;
            [DataMember(Name = "settings", IsRequired = true, Order = 2)] public Options Settings;
            [DataMember(Name = "photos", IsRequired = true, Order = 3)] public Entry[] Photos;
        }

        [DataContract]
        sealed class Entry
        {
            [DataMember(Name = "path", EmitDefaultValue = false, Order = 0)] public string File;
            [DataMember(Name = "sample", EmitDefaultValue = false, Order = 1)] public string Sample;
            [DataMember(Name = "picked", IsRequired = true, Order = 2)] public bool Picked;
            [DataMember(Name = "rotation", IsRequired = true, Order = 3)] public int Rotation;
            [DataMember(Name = "note", IsRequired = true, Order = 4)] public string Note;
            // Missing crop values mean center in older projects. Zero means the edge.
            [DataMember(Name = "cropX", EmitDefaultValue = false, Order = 5)] public double? CropX;
            [DataMember(Name = "cropY", EmitDefaultValue = false, Order = 6)] public double? CropY;
        }

        static DataContractJsonSerializer Serializer()
        {
            return new DataContractJsonSerializer(typeof(Document),
                new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 5000 });
        }

        public static void CheckPhotoPath(string absolute)
        {
            ValidateText(absolute, MaxPathLength);
            if (!Absolute(absolute.Replace('/', '\\')))
                throw new InvalidDataException("Choose a picture on a local drive.");
            string path = Validate(new Entry { File = absolute, Note = "" }, "");
            CheckLocal(path);
        }

        public static void Save(Stream output, Project project, string destinationPath)
        {
            if (output == null || !output.CanWrite) throw new ArgumentException("Choose a writable project file.");
            if (project == null || project.Photos == null || project.Photos.Count > MaxPhotos)
                throw new InvalidDataException("A project can contain up to 500 pictures.");
            string file = ProjectPath(destinationPath);
            string root = Folder(file);
            var document = new Document {
                Format = Version, Example = project.Example, Settings = Settings(project.Settings),
                Photos = new Entry[project.Photos.Count]
            };
            for (int i = 0; i < project.Photos.Count; i++)
            {
                Photo source = project.Photos[i];
                if (source == null) throw new InvalidDataException("A picture is missing from the project.");
                var entry = new Entry { Picked = source.Picked, Rotation = source.Rotation, Note = source.Note ?? "" };
                if (source.CropX != 0.5) entry.CropX = source.CropX;
                if (source.CropY != 0.5) entry.CropY = source.CropY;
                if (source.Path == null) entry.Sample = source.Name;
                else
                {
                    string path = source.Path;
                    if (String.Equals(file, path, StringComparison.OrdinalIgnoreCase) ||
                        (output is FileStream && String.Equals(((FileStream)output).Name, path, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Choose a project name different from your original pictures.");
                    entry.File = path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
                }
                string resolved = Validate(entry, root);
                if (resolved != null) CheckLocal(resolved);
                document.Photos[i] = entry;
            }
            using (var buffer = new MemoryStream())
            {
                Serializer().WriteObject(buffer, document);
                if (buffer.Length > MaxBytes) throw new InvalidDataException("Project exceeds the 8 MiB size limit.");
                buffer.WriteTo(output);
            }
        }

        public static Project Open(string file, Func<string, Photo> sampleByName, Action<int, int> progress,
                                   CancellationToken token, List<string> warnings)
        {
            token.ThrowIfCancellationRequested();
            file = ProjectPath(file);
            Document document = Read(file);
            if (document == null || document.Format != Version)
                throw new InvalidDataException("Unsupported Proofsheet project version.");
            if (document.Photos == null || document.Photos.Length > MaxPhotos)
                throw new InvalidDataException("A project must have a list of at most 500 pictures.");
            var project = new Project { Example = document.Example, Settings = Settings(document.Settings) };
            string root = Folder(file);
            string[] paths = new string[document.Photos.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                paths[i] = Validate(document.Photos[i], root);
            }
            for (int i = 0; i < paths.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                Entry entry = document.Photos[i];
                try
                {
                    Photo photo;
                    if (paths[i] == null)
                    {
                        Photo sample = sampleByName == null ? null : sampleByName(entry.Sample);
                        if (sample == null || sample.Path != null || sample.Name != entry.Sample)
                            throw new InvalidDataException("Example picture unavailable.");
                        photo = sample.Copy();
                    }
                    else
                    {
                        CheckLocal(paths[i]);
                        photo = Photo.Load(paths[i]);
                    }
                    photo.Picked = entry.Picked;
                    photo.Note = entry.Note;
                    photo.Rotation = entry.Rotation;
                    photo.CropX = entry.CropX ?? 0.5;
                    photo.CropY = entry.CropY ?? 0.5;
                    project.Photos.Add(photo);
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                        e is NotSupportedException || e is System.Security.SecurityException)) throw;
                    if (warnings != null)
                    {
                        string name = entry.Sample ?? Path.GetFileName(paths[i]);
                        warnings.Add(e.Message.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                            ? e.Message : name + " — " + e.Message);
                    }
                }
                if (progress != null) progress(i + 1, paths.Length);
            }
            token.ThrowIfCancellationRequested();
            return project;
        }

        static Document Read(string file)
        {
            var quotas = new XmlDictionaryReaderQuotas {
                MaxDepth = 10, MaxStringContentLength = 4096, MaxArrayLength = 1000,
                MaxBytesPerRead = 8192, MaxNameTableCharCount = 16384
            };
            using (var input = File.OpenRead(file))
            {
                if (input.Length == 0 || input.Length > MaxBytes)
                    throw new InvalidDataException("Project files must be nonempty and no larger than 8 MiB.");
                try
                {
                    byte[] json;
                    using (var binary = new BinaryReader(input)) json = binary.ReadBytes((int)input.Length);
                    int start = json.Length >= 3 && json[0] == 0xEF && json[1] == 0xBB && json[2] == 0xBF ? 3 : 0;
                    new UTF8Encoding(false, true).GetCharCount(json, start, json.Length - start);
                    CheckRoot(json, start);
                    using (var reader = JsonReaderWriterFactory.CreateJsonReader(json, start, json.Length - start,
                                                                                 Encoding.UTF8, quotas, null))
                    {
                        return (Document)Serializer().ReadObject(reader);
                    }
                }
                catch (Exception e)
                {
                    if (!(e is XmlException || e is SerializationException || e is FormatException ||
                        e is ArgumentException || e is OverflowException)) throw;
                    throw new InvalidDataException("This file is not a valid Proofsheet project.", e);
                }
            }
        }

        // The serializer silently ignores trailing JSON objects.
        static void CheckRoot(byte[] json, int start)
        {
            int depth = 0;
            bool quoted = false, closed = false;
            for (int i = start; i < json.Length; i++)
            {
                char c = (char)json[i];
                if (quoted)
                {
                    if (c == '\\') i++;
                    else if (c == '"') quoted = false;
                    continue;
                }
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') continue;
                if (closed || (depth == 0 && c != '{'))
                    throw new InvalidDataException("Expected a single Proofsheet project.");
                if (c == '"') quoted = true;
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') closed = --depth == 0;
            }
            if (!closed) throw new InvalidDataException("Incomplete project file.");
        }

        static Options Settings(Options original)
        {
            if (original == null) throw new InvalidDataException("Missing project settings.");
            var settings = original.Copy();
            ValidateText(settings.Title, 100);
            ValidateText(settings.Footer, 150);
            settings.Normalize();
            return settings;
        }

        static void ValidateText(string text, int limit)
        {
            if (text == null || text.Length > limit)
                throw new InvalidDataException("A project field is missing or too long.");
            for (int i = 0; i < text.Length; i++)
            {
                if (Char.IsSurrogatePair(text, i)) { i++; continue; }
                if (Char.IsSurrogate(text[i]) || Char.IsControl(text[i]))
                    throw new InvalidDataException("A project field contains an invalid character.");
            }
        }

        static string Folder(string path)
        {
            return Path.GetDirectoryName(path).TrimEnd('\\') + "\\";
        }

        static bool Absolute(string path)
        {
            return path.Length >= 3 && ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z'))
                   && path[1] == ':' && path[2] == '\\';
        }

        static string ProjectPath(string file)
        {
            if (String.IsNullOrWhiteSpace(file) || file.StartsWith("\\") || file.StartsWith("/") ||
                !file.EndsWith(".proofsheet", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a local .proofsheet file.");
            string path = Path.GetFullPath(file);
            if (!Absolute(path)) throw new InvalidDataException("Choose a local project folder.");
            foreach (string component in path.Substring(3).Split('\\')) ValidateName(component);
            CheckLocal(path);
            return path;
        }

        static void ValidateName(string component)
        {
            ValidateText(component, 255);
            if (component.Length == 0 || component.EndsWith(".", StringComparison.Ordinal) ||
                component.EndsWith(" ", StringComparison.Ordinal) || component.IndexOfAny(InvalidNameChars) >= 0)
                throw new InvalidDataException("Invalid file or folder name in project.");
            string stem = component.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (stem == "CON" || stem == "NUL" || stem == "PRN" || stem == "AUX" || stem == "CONIN$" ||
                stem == "CONOUT$" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                "0123456789\u00B9\u00B2\u00B3".IndexOf(stem[3]) >= 0))
                throw new InvalidDataException("Device names are not valid project references.");
        }

        static string Validate(Entry entry, string root)
        {
            if (entry == null || (entry.File == null) == (entry.Sample == null))
                throw new InvalidDataException("Each picture needs one file or example name.");
            ValidateText(entry.Note, 512);
            if (entry.Rotation % 90 != 0) throw new InvalidDataException("Invalid picture rotation.");
            entry.Rotation = ((entry.Rotation % 360) + 360) % 360;
            if (entry.Sample != null) { ValidateName(entry.Sample); return null; }
            ValidateText(entry.File, MaxPathLength);
            string path = entry.File.Replace('/', '\\');
            bool absolute = Absolute(path);
            if (path.StartsWith("\\", StringComparison.Ordinal) || (!absolute && path.IndexOf(':') >= 0))
                throw new InvalidDataException("Project pictures must be on a local drive or inside the project folder.");
            string tail = absolute ? path.Substring(3) : path;
            foreach (string component in tail.Split('\\')) ValidateName(component);
            if (!Photo.Supports(tail)) throw new InvalidDataException("Unsupported picture type in project.");
            return absolute ? path : root + path;
        }

        static void CheckLocal(string path)
        {
            if (new DriveInfo(path.Substring(0, 3)).DriveType == DriveType.Network)
                throw new InvalidDataException("Copy network files to a local drive before using them in a project.");
            int offset = 3;
            while (true)
            {
                int end = path.IndexOf('\\', offset);
                string current = end < 0 ? path : path.Substring(0, end);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(current); }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Project references must use regular local files and folders.");
                if (end < 0) return;
                offset = end + 1;
            }
        }
    }
}

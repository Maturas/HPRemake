using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// Schema-free structural check of a tagged property list: every value whose layout follows from the tag
    /// type alone is decoded and must consume exactly its tag size (Byte 1, Int/Float 4, Name/Object one
    /// compact index that is in range, Str one FString, Vector/Rotator 12). Struct/Array payloads that need a
    /// class schema are only bounds-checked here; the typed decoder (Script area) covers them.
    /// </summary>
    public static class PropertyCheck
    {
        public static List<string> Validate(PropertyList props, int exportEnd)
        {
            var errors = new List<string>();
            var pkg = props.Package;
            foreach (var t in props.Tags)
            {
                if (t.ValueOffset + t.Size > exportEnd)
                {
                    errors.Add($"{t}: value passes the export end");
                    continue;
                }
                var r = new UReader(pkg.Data, t.ValueOffset, t.ValueOffset + t.Size);
                try
                {
                    switch (t.Type)
                    {
                        case PropertyType.Byte:
                            if (t.Size != 1) errors.Add($"{t}: byte size {t.Size}");
                            break;
                        case PropertyType.Int:
                        case PropertyType.Float:
                            if (t.Size != 4) errors.Add($"{t}: size {t.Size}");
                            break;
                        case PropertyType.Bool:
                            break;
                        case PropertyType.Name:
                            {
                                int n = r.Index();
                                if (n < 0 || n >= pkg.Names.Count) errors.Add($"{t}: name index {n}");
                                if (!r.AtEnd) errors.Add($"{t}: {r.Remaining} bytes after name");
                                break;
                            }
                        case PropertyType.Object:
                        case PropertyType.Class:
                            {
                                int o = r.Index();
                                if (o > pkg.Exports.Count || -o > pkg.Imports.Count) errors.Add($"{t}: object ref {o} out of range");
                                if (!r.AtEnd) errors.Add($"{t}: {r.Remaining} bytes after object ref");
                                break;
                            }
                        case PropertyType.Str:
                        case PropertyType.String:
                            r.FString();
                            if (!r.AtEnd) errors.Add($"{t}: {r.Remaining} bytes after string");
                            break;
                        case PropertyType.Vector:
                        case PropertyType.Rotator:
                            if (t.Size != 12) errors.Add($"{t}: size {t.Size}");
                            break;
                        case PropertyType.Struct:
                            if ((t.StructName == "Vector" || t.StructName == "Rotator") && t.Size != 12)
                                errors.Add($"{t}: size {t.Size}");
                            else if (t.StructName == "Color" && t.Size != 4)
                                errors.Add($"{t}: size {t.Size}");
                            else if (t.Size <= 0) errors.Add($"{t}: empty struct");
                            break;
                        case PropertyType.Array:
                            {
                                int n = r.Index();
                                if (n < 0 || n > t.Size) errors.Add($"{t}: array count {n}");
                                break;
                            }
                        default:
                            errors.Add($"{t}: unexpected property type {(int)t.Type}");
                            break;
                    }
                }
                catch (UFormatException ex)
                {
                    errors.Add($"{t}: {ex.Message}");
                }
            }
            return errors;
        }
    }
}

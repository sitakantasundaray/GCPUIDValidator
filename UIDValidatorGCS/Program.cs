using System.Text;

namespace UIDValidatorGCS
{
    internal class Program
    {
        private static readonly HashSet<string> ApprovedFacilities = new() { "ADDRESS", "FACILITY_2" };
        static async Task Main()
        {
            // Set path to your service account key
            Environment.SetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS", "gcp-key.json");

            string bucketName = "spsf-arizon-inbound-uid-data-dev";

            // Initialize GCS client
            var storageClient = StorageClient.Create();

            // Load JSON schema
            var schemaJson = await File.ReadAllTextAsync("uid_schema.json");
            var schema = await JsonSchema.FromJsonAsync(schemaJson);

            Console.WriteLine($"Reading files from bucket: {bucketName}");

            // List objects in bucket
            var objects = storageClient.ListObjects(bucketName, "");

            foreach (var obj in objects)
            {
                Console.WriteLine($"\nProcessing file: {obj.Name}");

                // Download file content
                using var ms = new MemoryStream();
                await storageClient.DownloadObjectAsync(bucketName, obj.Name, ms);
                ms.Position = 0;
                string jsonContent = new StreamReader(ms).ReadToEnd();

                // Validate against schema
                var errors = schema.Validate(jsonContent);
                if (errors.Count > 0)
                {
                    Console.WriteLine($"Validation failed for {obj.Name}:");
                    foreach (var e in errors)
                        Console.WriteLine($" - {e.Path}: {e.Kind}");

                    // Move invalid file to 'invalid/' folder in bucket
                    using var invalidStream = new MemoryStream(Encoding.UTF8.GetBytes(jsonContent));
                    await storageClient.UploadObjectAsync(bucketName, $"invalid/{obj.Name}", "application/json", invalidStream);
                    continue;
                }

                // Extract metadata
                var dataObj = JObject.Parse(jsonContent);
                var payload = dataObj["payload"];
                string vendorFacility = payload["vendorProcessingFacilityId"]?.ToString();

                if (!ApprovedFacilities.Contains(vendorFacility))
                {
                    Console.WriteLine($"Invalid Vendor Facility: {vendorFacility}");
                    // Move to invalid folder
                    using var invalidStream = new MemoryStream(Encoding.UTF8.GetBytes(jsonContent));
                    await storageClient.UploadObjectAsync(bucketName, $"invalid/{obj.Name}", "application/json", invalidStream);
                    continue;
                }

                var metadata = new VendorMetadata
                {
                    LabelVendorID = payload["vendorId"]?.ToString(),
                    VendorFacilityID = vendorFacility,
                    ShipToDate = payload["shipDate"]?.ToString(),
                    ShipToLocation = payload["shipToLocation"]?.ToString(),
                    ProductSKU = payload["lot"]?["productSKU"]?.ToString(),
                    LotNumber = payload["lot"]?["lotId"]?.ToString()
                };

                foreach (var caseItem in payload["lot"]["cases"])
                {
                    foreach (var roll in caseItem["rolls"])
                    {
                        metadata.RollNumbers.Add(roll["rollId"]?.ToString());
                    }
                }

                Console.WriteLine("Metadata extracted successfully:");
                Console.WriteLine($"Vendor ID: {metadata.LabelVendorID}");
                Console.WriteLine($"Facility: {metadata.VendorFacilityID}");
                Console.WriteLine($"Lot: {metadata.LotNumber}");
                Console.WriteLine($"Rolls: {string.Join(", ", metadata.RollNumbers)}");
            }

            Console.WriteLine("\nProcessing complete.");
        }
    }
}

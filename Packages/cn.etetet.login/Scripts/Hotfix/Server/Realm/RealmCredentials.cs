using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ET.Server
{
    public static class RealmCredentials
    {
        private const int HashRounds = 600000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        private static byte[] Derive(string password, byte[] salt)
        {
#if NET8_0_OR_GREATER
            return Rfc2898DeriveBytes.Pbkdf2(password, salt, HashRounds, HashAlgorithmName.SHA256, HashBytes);
#else
            using Rfc2898DeriveBytes kdf = new(password, salt, HashRounds, HashAlgorithmName.SHA256);
            return kdf.GetBytes(HashBytes);
#endif
        }

        public static async ETTask<bool> Authenticate(Scene root, string account, string password)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length > 256 || string.IsNullOrWhiteSpace(account) || account.Length > 128)
            {
                return false;
            }

            IMongoCollection<BsonDocument> rows = GateSessionOwnership.Collection(root);
            var filter = new BsonDocument("_id", account);
            ProjectionDefinition<BsonDocument> credentialFields = Builders<BsonDocument>.Projection
                    .Include("CredentialVersion").Include("PasswordHash").Include("PasswordSalt");
            BsonDocument row = await rows.Find(filter).Project(credentialFields).FirstOrDefaultAsync();
            if (row == null)
            {
                byte[] salt = new byte[SaltBytes];
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
                byte[] hash = await Task.Run(() => Derive(password, salt));
                var record = new BsonDocument
                {
                    { "_id", account }, { "RoleId", IdGenerater.Instance.GenerateId() }, { "CredentialVersion", 1 },
                    { "PasswordSalt", new BsonBinaryData(salt) }, { "PasswordHash", new BsonBinaryData(hash) },
                    { "Epoch", 0L }, { "Until", new BsonDateTime(0L) }, { "Active", false }
                };
                try
                {
                    await rows.InsertOneAsync(record);
                    return true;
                }
                catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
                {
                    row = await rows.Find(filter).Project(credentialFields).FirstOrDefaultAsync();
                    if (row == null) throw;
                }
            }

            // Records created by an older release must be enrolled through a verified
            // migration. Never claim an existing role using an unverified password.
            if (row.GetValue("CredentialVersion", 0).ToInt32() != 1) return false;
            byte[] expected = row["PasswordHash"].AsByteArray;
            byte[] persistedSalt = row["PasswordSalt"].AsByteArray;
            byte[] actual = await Task.Run(() => Derive(password, persistedSalt));
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
    }
}
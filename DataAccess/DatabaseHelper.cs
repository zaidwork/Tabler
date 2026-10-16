using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using DoubleShoter.Models;
using DoubleShoter.Helpers;

namespace DoubleShoter.DataAccess
{
    public class DatabaseHelper
    {
        private static string DbPath => DoubleShoter.Helpers.AppPaths.DbPath;
        private static string ConnectionString => $"Data Source={DbPath}";

        public static void InitializeDatabase()
        {
            // Create DB directory if needed
            var dir = Path.GetDirectoryName(DbPath);
            if (dir != null && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Perform database self-healing check on startup
            PerformDatabaseSelfHealing();

            // Run automatic daily backup before opening connections
            RunAutomaticBackup();

            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();

                // Enable WAL mode (Write-Ahead Logging), Memory-Mapped I/O (up to 256MB), auto-checkpoint and B-Tree optimizer for 2.5+ years stability
                using (var pragmaCmd = new SqliteCommand("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA mmap_size=268435456; PRAGMA wal_autocheckpoint=1000; PRAGMA optimize;", connection))
                {
                    pragmaCmd.ExecuteNonQuery();
                }

                // Optimize cache (4MB RAM) and temporary storage for low-spec Celeron J1900 with 4GB RAM
                using (var cacheCmd = new SqliteCommand("PRAGMA cache_size = -4000; PRAGMA temp_store = MEMORY;", connection))
                {
                    cacheCmd.ExecuteNonQuery();
                }



                // Clean up any database rows with ID values exceeding 32-bit signed integer limits to prevent overflow crashes
                using (var cleanupTransaction = connection.BeginTransaction())
                {
                    try
                    {
                        using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Free', currentOrderId = NULL WHERE currentOrderId > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }
                        using (var cmd = new SqliteCommand("DELETE FROM debts WHERE orderId > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }
                        using (var cmd = new SqliteCommand("DELETE FROM debt_payments WHERE id > 2147483647 OR shiftId > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }
                        using (var cmd = new SqliteCommand("DELETE FROM orders WHERE id > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }

                        using (var cmd = new SqliteCommand("DELETE FROM products WHERE id > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }
                        using (var cmd = new SqliteCommand("DELETE FROM categories WHERE id > 2147483647;", connection, cleanupTransaction))
                        {
                            cmd.ExecuteNonQuery();
                        }
                        cleanupTransaction.Commit();
                    }
                    catch (Exception exCleanup)
                    {
                        cleanupTransaction.Rollback();
                        System.Diagnostics.Debug.WriteLine($"Failed to execute startup database cleanup: {exCleanup.Message}");
                    }
                }

                // Check and configure auto_vacuum to INCREMENTAL
                int currentAutoVacuum = 0;
                using (var getVacuumCmd = new SqliteCommand("PRAGMA auto_vacuum;", connection))
                {
                    var val = getVacuumCmd.ExecuteScalar();
                    if (val != null)
                    {
                        currentAutoVacuum = Convert.ToInt32(val);
                    }
                }
                if (currentAutoVacuum != 2) // 2 is INCREMENTAL
                {
                    using (var setVacuumCmd = new SqliteCommand("PRAGMA auto_vacuum = INCREMENTAL; VACUUM;", connection))
                    {
                        setVacuumCmd.ExecuteNonQuery();
                    }
                }

                // Run incremental vacuum on startup to clean up leftover space (limit to 50 pages)
                using (var incVacuumCmd = new SqliteCommand("PRAGMA incremental_vacuum(50);", connection))
                {
                    incVacuumCmd.ExecuteNonQuery();
                }

                // Run checkpoint to flush WAL pages to the main database file
                using (var pragmaCkpt = new SqliteCommand("PRAGMA wal_checkpoint(PASSIVE);", connection))
                {
                    pragmaCkpt.ExecuteNonQuery();
                }

                // Optimize query plans based on table sizes/statistics
                using (var pragmaOpt = new SqliteCommand("PRAGMA optimize;", connection))
                {
                    pragmaOpt.ExecuteNonQuery();
                }

                // 1. Create tables
                string createTablesSql = @"
                    CREATE TABLE IF NOT EXISTS users (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        username TEXT NOT NULL,
                        pin TEXT NOT NULL UNIQUE,
                        role TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS categories (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        nameAr TEXT NOT NULL,
                        icon TEXT NOT NULL,
                        isArchived INTEGER DEFAULT 0
                    );

                    CREATE TABLE IF NOT EXISTS products (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        nameAr TEXT NOT NULL,
                        categoryId INTEGER NOT NULL,
                        price REAL NOT NULL,
                        unit TEXT NOT NULL,
                        modifiersJson TEXT NOT NULL DEFAULT '[]',
                        isArchived INTEGER DEFAULT 0,
                        recipeJson TEXT NOT NULL DEFAULT '{}'
                    );

                    CREATE TABLE IF NOT EXISTS inventory (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        nameAr TEXT NOT NULL,
                        stockLevel REAL NOT NULL,
                        unit TEXT NOT NULL,
                        minStockLevel REAL NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS tables (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        number INTEGER NOT NULL UNIQUE,
                        status TEXT NOT NULL DEFAULT 'Free',
                        currentOrderId INTEGER NULL
                    );

                    CREATE TABLE IF NOT EXISTS orders (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        tableId INTEGER NOT NULL,
                        cashierId INTEGER NOT NULL,
                        itemsJson TEXT NOT NULL DEFAULT '[]',
                        total REAL NOT NULL,
                        paymentMethod TEXT NOT NULL DEFAULT 'Cash',
                        status TEXT NOT NULL DEFAULT 'Active',
                        createdAt TEXT NOT NULL,
                        completedAt TEXT NULL
                    );

                    CREATE TABLE IF NOT EXISTS shifts (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        cashierId INTEGER NOT NULL,
                        startTime TEXT NOT NULL,
                        endTime TEXT NULL,
                        startingCash REAL NOT NULL,
                        endingCash REAL NULL,
                        status TEXT NOT NULL DEFAULT 'Open'
                    );

                    CREATE TABLE IF NOT EXISTS expenses (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        shiftId INTEGER NOT NULL,
                        amount REAL NOT NULL,
                        description TEXT NOT NULL,
                        createdAt TEXT NOT NULL,
                        inventoryItemId INTEGER NULL,
                        quantity REAL DEFAULT 0
                    );

                    CREATE TABLE IF NOT EXISTS debtors (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        name TEXT NOT NULL UNIQUE,
                        phone TEXT NULL,
                        createdAt TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS debts (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        debtorId INTEGER NOT NULL,
                        orderId INTEGER NULL,
                        amount REAL NOT NULL,
                        remainingAmount REAL NOT NULL,
                        notes TEXT NULL,
                        createdAt TEXT NOT NULL,
                        status TEXT NOT NULL DEFAULT 'Pending',
                        FOREIGN KEY(debtorId) REFERENCES debtors(id)
                    );

                    CREATE TABLE IF NOT EXISTS debt_payments (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        debtorId INTEGER NOT NULL,
                        debtId INTEGER NULL,
                        amountPaid REAL NOT NULL,
                        paymentMethod TEXT NOT NULL DEFAULT 'Cash',
                        notes TEXT NULL,
                        paidAt TEXT NOT NULL,
                        shiftId INTEGER NULL,
                        FOREIGN KEY(debtorId) REFERENCES debtors(id),
                        FOREIGN KEY(debtId) REFERENCES debts(id),
                        FOREIGN KEY(shiftId) REFERENCES shifts(id)
                    );

                    CREATE TABLE IF NOT EXISTS audit_logs (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        userId INTEGER NOT NULL,
                        username TEXT NOT NULL,
                        action TEXT NOT NULL,
                        details TEXT NOT NULL,
                        createdAt TEXT NOT NULL
                    );



                    -- Index optimizations to support 100k+ transactions smoothly
                    CREATE INDEX IF NOT EXISTS idx_debts_debtorId ON debts(debtorId);
                    CREATE INDEX IF NOT EXISTS idx_debt_payments_debtorId ON debt_payments(debtorId);
                    CREATE INDEX IF NOT EXISTS idx_debt_payments_debtId ON debt_payments(debtId);

                    CREATE INDEX IF NOT EXISTS idx_orders_createdAt ON orders(createdAt);
                    CREATE INDEX IF NOT EXISTS idx_orders_completedAt ON orders(completedAt);
                    CREATE INDEX IF NOT EXISTS idx_orders_tableId_status ON orders(tableId, status);
                    CREATE INDEX IF NOT EXISTS idx_orders_cashierId ON orders(cashierId);
                    
                    CREATE INDEX IF NOT EXISTS idx_shifts_cashierId ON shifts(cashierId);
                    CREATE INDEX IF NOT EXISTS idx_shifts_status ON shifts(status);
                    CREATE INDEX IF NOT EXISTS idx_shifts_startTime ON shifts(startTime);
                    
                    CREATE INDEX IF NOT EXISTS idx_expenses_shiftId ON expenses(shiftId);
                    
                    CREATE INDEX IF NOT EXISTS idx_products_categoryId ON products(categoryId);
                    CREATE INDEX IF NOT EXISTS idx_products_isArchived ON products(isArchived);
                    CREATE INDEX IF NOT EXISTS idx_products_cat_archived ON products(categoryId, isArchived);
                    CREATE INDEX IF NOT EXISTS idx_orders_status_created ON orders(status, createdAt DESC);

                    
                    CREATE INDEX IF NOT EXISTS idx_categories_isArchived ON categories(isArchived);
                    CREATE INDEX IF NOT EXISTS idx_audit_logs_createdAt ON audit_logs(createdAt);
                    CREATE INDEX IF NOT EXISTS idx_audit_logs_userId ON audit_logs(userId);
                ";

                using (var command = new SqliteCommand(createTablesSql, connection))
                {
                    command.ExecuteNonQuery();
                }

                // Add imagePath and sizesJson columns if they do not exist
                AddColumnIfNotExists(connection, "categories", "imagePath", "TEXT NULL");
                AddColumnIfNotExists(connection, "products", "imagePath", "TEXT NULL");
                AddColumnIfNotExists(connection, "products", "sizesJson", "TEXT NOT NULL DEFAULT '[]'");
                AddColumnIfNotExists(connection, "expenses", "inventoryItemId", "INTEGER NULL");
                AddColumnIfNotExists(connection, "expenses", "quantity", "REAL DEFAULT 0");
                AddColumnIfNotExists(connection, "orders", "discount", "REAL DEFAULT 0");
                AddColumnIfNotExists(connection, "orders", "notes", "TEXT NULL");
                AddColumnIfNotExists(connection, "shifts", "expectedCash", "REAL DEFAULT 0");
                AddColumnIfNotExists(connection, "shifts", "shortageOverage", "REAL DEFAULT 0");
                AddColumnIfNotExists(connection, "users", "rating", "REAL DEFAULT 5.0");
                AddColumnIfNotExists(connection, "users", "evaluationNotes", "TEXT NULL");

                // 2. Seed default data if empty
                SeedData(connection);

                // Ensure Fridge Drinks Category and Products are seeded & positioned first
                EnsureFridgeDrinksCategoryAndProducts(connection);

                // Auto-migrate previous default admin name to Hussein
                using (var updateAdminCmd = new SqliteCommand("UPDATE users SET username = 'حسين (مدير)' WHERE username = 'أحمد (مدير)';", connection))
                {
                    updateAdminCmd.ExecuteNonQuery();
                }

                // 3. One-time clean wipe of transactional data (orders, shifts, expenses) and reset table statuses
                string flagPath = Path.Combine(dir ?? DoubleShoter.Helpers.AppPaths.AppDataFolder, "db_clean_wipe_v4.flag");
                if (!File.Exists(flagPath))
                {
                    using (var transaction = connection.BeginTransaction())
                    {
                        try
                        {
                            using (var cmd = new SqliteCommand("DELETE FROM debt_payments;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM debts;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM debtors;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM expenses;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM orders;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM shifts;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("DELETE FROM sqlite_sequence WHERE name IN ('orders', 'shifts', 'expenses', 'debt_payments', 'debts', 'debtors');", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Free', currentOrderId = NULL;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                            transaction.Commit();
                            File.WriteAllText(flagPath, $"Cleaned on {DateTime.Now}");
                        }
                        catch (Exception)
                        {
                            transaction.Rollback();
                        }
                    }
                }
            }
        }

        public static void RunAutomaticBackup()
        {
            try
            {
                string backupsDir = Path.Combine(DoubleShoter.Helpers.AppPaths.AppDataFolder, "AutoBackups");
                if (!Directory.Exists(backupsDir))
                {
                    Directory.CreateDirectory(backupsDir);
                }

                string todayStr = DateTime.Now.ToString("yyyy_MM_dd");
                string backupFileName = $"autobackup_{todayStr}.db";
                string backupFilePath = Path.Combine(backupsDir, backupFileName);

                // Check if backup has already been made today
                if (!File.Exists(backupFilePath) && File.Exists(DbPath))
                {
                    // Copy database file
                    File.Copy(DbPath, backupFilePath, true);
                    System.Diagnostics.Debug.WriteLine($"Created daily backup: {backupFileName}");
                }

                // Clean up backups older than 30 days
                var dirInfo = new DirectoryInfo(backupsDir);
                var files = dirInfo.GetFiles("autobackup_*.db");
                DateTime cutoffDate = DateTime.Now.AddDays(-30);

                foreach (var file in files)
                {
                    try
                    {
                        // File name format: autobackup_yyyy_MM_dd.db
                        string datePart = file.Name.Replace("autobackup_", "").Replace(".db", "");
                        if (DateTime.TryParseExact(datePart, "yyyy_MM_dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime backupDate))
                        {
                            if (backupDate < cutoffDate)
                            {
                                file.Delete();
                                System.Diagnostics.Debug.WriteLine($"Deleted old backup: {file.Name}");
                            }
                        }
                    }
                    catch (Exception fileEx)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to process old backup file {file.Name}: {fileEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error running automatic backups: {ex.Message}");
            }
        }

        public static bool CheckAvailableDiskSpace(out long freeBytes)
        {
            freeBytes = 0;
            try
            {
                string appDrive = Path.GetPathRoot(DoubleShoter.Helpers.AppPaths.AppDataFolder) ?? "C:\\";
                var driveInfo = new DriveInfo(appDrive);
                freeBytes = driveInfo.AvailableFreeSpace;
                
                // 500 MB limit
                long minBytes = 500L * 1024 * 1024; 
                return freeBytes >= minBytes;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error checking disk space: {ex.Message}");
                // If checking fails, assume OK to avoid blocking startup, but log it
                return true; 
            }
        }

        public static void PerformDatabaseSelfHealing()
        {
            if (!File.Exists(DbPath)) return;

            bool isCorrupt = false;
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();
                    using (var cmd = new SqliteCommand("PRAGMA integrity_check(1);", connection))
                    {
                        var result = cmd.ExecuteScalar()?.ToString();
                        if (result != "ok")
                        {
                            isCorrupt = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Integrity check failed with exception, database is likely corrupt: {ex.Message}");
                isCorrupt = true;
            }

            if (isCorrupt)
            {
                try
                {
                    string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    string baseDir = Path.GetDirectoryName(DbPath) ?? AppPaths.AppDataFolder;
                    string corruptBackupPath = Path.Combine(baseDir, $"OMERTA_Cafe_corrupt_{timestamp}.db");
                    
                    // Force garbage collection to release any locked file handles of SQLite
                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    // Rename main DB file
                    if (File.Exists(DbPath))
                    {
                        File.Move(DbPath, corruptBackupPath);
                    }

                    // Delete WAL journal files to prevent corruption carry-over
                    string walPath = DbPath + "-wal";
                    string shmPath = DbPath + "-shm";
                    if (File.Exists(walPath)) File.Delete(walPath);
                    if (File.Exists(shmPath)) File.Delete(shmPath);

                    // Find latest automatic backup
                    string backupsDir = Path.Combine(AppPaths.AppDataFolder, "AutoBackups");
                    if (Directory.Exists(backupsDir))
                    {
                        var dirInfo = new DirectoryInfo(backupsDir);
                        var backupFiles = dirInfo.GetFiles("autobackup_*.db");
                        
                        FileInfo? latestBackup = null;
                        DateTime latestDate = DateTime.MinValue;

                        foreach (var file in backupFiles)
                        {
                            string datePart = file.Name.Replace("autobackup_", "").Replace(".db", "");
                            if (DateTime.TryParseExact(datePart, "yyyy_MM_dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime bkpDate))
                            {
                                if (bkpDate > latestDate)
                                {
                                    latestDate = bkpDate;
                                    latestBackup = file;
                                }
                            }
                        }

                        if (latestBackup != null)
                        {
                            File.Copy(latestBackup.FullName, DbPath, true);
                            
                            // Log to crash log
                            string logPath = DoubleShoter.Helpers.AppPaths.LogPath;
                            string logText = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] DATABASE SELF-HEALING ACTIVATED\n" +
                                             $"Main database was corrupt. Backed up corrupt file to: {corruptBackupPath}\n" +
                                             $"Successfully restored healthy database from backup: {latestBackup.Name}\n" +
                                             new string('=', 80) + "\n";
                            try { File.AppendAllText(logPath, logText); } catch { }
                        }
                    }
                }
                catch (Exception exRecovery)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to execute database self-healing recovery: {exRecovery.Message}");
                }
            }
        }

        public static void RunWeeklyMaintenance()
        {
            try
            {
                string flagPath = Path.Combine(AppPaths.AppDataFolder, "weekly_maint.flag");
                bool needsMaintenance = true;

                if (File.Exists(flagPath))
                {
                    string content = File.ReadAllText(flagPath);
                    if (DateTime.TryParseExact(content.Trim(), "yyyy_MM_dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime lastMaintDate))
                    {
                        if ((DateTime.Now.Date - lastMaintDate.Date).TotalDays < 7)
                        {
                            needsMaintenance = false;
                        }
                    }
                }

                if (needsMaintenance)
                {
                    using (var connection = new SqliteConnection(ConnectionString))
                    {
                        connection.Open();
                        
                        // Rebuild all indexes to optimize query execution plans
                        using (var cmdReindex = new SqliteCommand("REINDEX;", connection))
                        {
                            cmdReindex.ExecuteNonQuery();
                        }

                        // Collect statistics about tables and indexes for the query planner
                        using (var cmdAnalyze = new SqliteCommand("ANALYZE;", connection))
                        {
                            cmdAnalyze.ExecuteNonQuery();
                        }
                    }

                    File.WriteAllText(flagPath, DateTime.Now.ToString("yyyy_MM_dd"));
                    System.Diagnostics.Debug.WriteLine("Weekly SQLite reindexing and analysis maintenance completed successfully.");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to run weekly database maintenance: {ex.Message}");
            }
        }

        private static void AddColumnIfNotExists(SqliteConnection connection, string tableName, string columnName, string columnType)
        {
            bool exists = false;
            using (var cmd = new SqliteCommand($"PRAGMA table_info({tableName})", connection))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(1).Equals(columnName, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
            }

            if (!exists)
            {
                using (var cmd = new SqliteCommand($"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnType}", connection))
                {
                    cmd.ExecuteNonQuery();
                }
            }
        }

        private static void SeedData(SqliteConnection connection)
        {
            // Seed Users
            long userCount = 0;
            using (var checkCmd = new SqliteCommand("SELECT COUNT(*) FROM users", connection))
            {
                userCount = (long)(checkCmd.ExecuteScalar() ?? 0L);
            }

            if (userCount == 0)
            {
                using (var insertUser = new SqliteCommand(@"
                    INSERT INTO users (username, pin, role) VALUES 
                    ('حسين (مدير)', '1234', 'Admin');", connection))
                {
                    insertUser.ExecuteNonQuery();
                }

                using (var insertCategories = new SqliteCommand(@"
                    INSERT INTO categories (id, nameAr, icon) VALUES 
                    (1, '☕ مشروبات ساخنة', 'Coffee'),
                    (2, '🧊 المشروبات الباردة (القهوة والآيس)', 'GlassWater'),
                    (3, '🥤 ميلك شيك', 'GlassWater'),
                    (4, '🍃 الموهيتو', 'GlassWater'),
                    (5, '🥤 مشروبات باردة منوعة ومشروبات طاقة', 'GlassWater'),
                    (6, '🍊 المشروبات الطبيعية (موسمية)', 'GlassWater'),
                    (7, '🍰 الحلويات', 'Cake'),
                    (8, '💨 منيو الأراجيل', 'Flame');", connection))
                {
                    insertCategories.ExecuteNonQuery();
                }

                using (var insertInventory = new SqliteCommand(@"
                    INSERT INTO inventory (nameAr, stockLevel, unit, minStockLevel) VALUES 
                    ('حبوب القهوة', 5000, 'Grams', 500),
                    ('حليب كامل الدسم', 10000, 'ml', 1000),
                    ('برتقال', 100, 'Pieces', 10);", connection))
                {
                    insertInventory.ExecuteNonQuery();
                }

                using (var insertProducts = new SqliteCommand(@"
                    INSERT INTO products (id, nameAr, categoryId, price, unit, modifiersJson, isArchived, recipeJson, imagePath, sizesJson) VALUES
                    (1, 'أمريكانو', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRtmm0eYMJ5qXD8Id0a410rcGSYBn96Om7HUXzdpAik5cFFGHGvNkhbM-8&s=10', '[]'),
                    (2, 'نسكافيه', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://upload.wikimedia.org/wikipedia/commons/2/2f/Nescaf%C3%A8_instant_coffee%2C_2019-%2801%29.jpg', '[]'),
                    (3, 'كابتشينو', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS2wFmecyGTmbOmqolfiLar0X6dazFpDhkRbC37fI7WRhtK8a-GRPNDQ_0&s=10', '[]'),
                    (4, 'شوكو', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ytimg.com/vi/q6TAsQ5zbVI/maxresdefault.jpg', '[]'),
                    (5, 'هافوخ', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://yalamenus.com/menus/api/files/16770095618567041.png', '[]'),
                    (6, 'كافيه لاتيه', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcR8wqAInos73_MbcgPNW2bcuuw6xwIDc07iYOpGQwmlHyfc_IIBVD0EL08&s=10', '[]'),
                    (7, 'فرنش بندق', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://modo3.com/thumbs/fit630x300/97433/1467459419/%D8%B7%D8%B1%D9%8A%D9%82%D8%A9_%D8%A7%D9%84%D9%82%D9%87%D9%88%D8%A9_%D8%A7%D9%84%D9%81%D8%B1%D9%86%D8%B3%D9%8A%D8%A9_%D8%A8%D8%A7%D9%84%D8%A8%D9%86%D8%AF%D9%82.jpg', '[]'),
                    (8, 'هوت شوكولاتة', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://s7d1.scene7.com/is/image/mcdonalds/mcd-Hot-Chocolate-uae-1223:nutrition-calculator-tile?wid=822&hei=822&dpr=off', '[]'),
                    (9, 'هوت نوتيلا', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQfD2rgVXwFSDNoCpXsAootbTOoID7_32dTGqcLd6xvePz2_eufdmi4Drk&s=10', '[]'),
                    (10, 'هوت بستاشيو', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS04QPetB9HwB517Pg-e3W2rkFoMO998_BvT1tX_HDTqNUMlur2FCQu6Vlf&s=10', '[]'),
                    (11, 'موكا', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSsfD0rZRIZDDGGyV9wOxutglx_xSQphrVGxIx_kasD0VZVO28DIvvUMI2Q&s=10', '[]'),
                    (12, 'قهوة عربية', 1, 7.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQLRr_JCG25-fXsolS3aRZmYbVsjVCG6QNivU-mVwNX-d3sn0XP3MU1Rpz4&s=10', '[]'),
                    (13, 'شاي', 1, 5.00, 'Pieces', '[]', 0, '{}', 'https://awany.sa/wp-content/uploads/2024/02/%D9%83%D8%A7%D8%B3-%D8%B4%D8%A7%D9%8A-%D8%B4%D9%81%D8%A7%D9%81.webp', '[]'),
                    (14, 'آيس كوفي', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://cdn.shopify.com/s/files/1/0642/0158/8951/files/e577860a00c021fbf86360f956588847_480x480.webp?v=1732791723', '[]'),
                    (15, 'آيس كوفي زيرو', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQjClKzgzdRYSDT54tjA-tMfRUlAYlMcPRGjtFzPm0-6Tz5ItmSc25NYPuf&s=10', '[]'),
                    (16, 'آيس أمريكانو', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcT2cxX86--mVBtRADFDST27L8EqllLxO19g-rMpJOXIU-sD90Z3p0gR6Ac8&s=10', '[]'),
                    (17, 'آيس لاتيه', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRhyQcmAMv-pXh7r_4oVvo7ZJOF-EBxmYRpama4xjMXwQ&s=10', '[]'),
                    (18, 'آيس كراميل لاتيه', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSxE9GjUMSCoMwvQ-bsLQru8GjokM17yH96UoVmBzJIGlrYQuFvpPCFZuTF&s=10', '[]'),
                    (19, 'آيس فانيلا لاتيه', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTCMgROLzrLdEg-05yzLHZz0ZWtzpB5uM6f77sNep6LFA&s=10', '[]'),
                    (20, 'آيس موكا', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTTSoevcwohf37zBHKrmfyHMLUB0XWHXqZJpB6zqMDOMd-gPzpc7qIF6L6f&s=10', '[]'),
                    (21, 'آيس سبانيش لاتيه', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTeI1lV5-KfAwNFWI_WAXOX4uvKU-ajSXrb0pmCKov4Tg&s=10', '[]'),
                    (22, 'آيس تي خوخ', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRSToLz9Y8KIfhKoo_kmnQ3xgam2ygq323nxnpxsbQZoeoxnIT81jT--Ng&s=10', '[]'),
                    (23, 'ميلك شيك نوتيلا', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTTtHXuHgNXqT2YL48fT6ISBB4m7yyqvaSi2fwJ1X9S_CDFseRNoCCz3FNU&s=10', '[]'),
                    (24, 'ميلك شيك لوتس', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTXlYwC9NP1t5vQ9hEepQdnrSi5ngK_kgeqtAFBt90czg7Q0nBJaJr-3lNp&s=10', '[]'),
                    (25, 'ميلك شيك بستاشيو', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSoVSNSR8n3VSEjPLd2qseqXEpfMEoVwWp2n80YFd_UGKxRpTp6vsT3dLA&s=10', '[]'),
                    (26, 'ميلك شيك كيندر', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQnE96eE8zxeXe8gqw2r48IOGqlbD2lkUuGq8y3lKuu0Dxgwi9VoSKqNYE&s=10', '[]'),
                    (27, 'ميلك شيك أوريو', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://hanakoleah.com/wp-content/uploads/2025/08/%D9%85%D9%8A%D9%84%D9%83-%D8%B4%D9%8A%D9%83-%D8%A7%D9%88%D8%B1%D9%8A%D9%883.000.jpg', '[]'),
                    (28, 'ميلك شيك فراولة', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://hanakoleah.com/wp-content/uploads/2025/08/%D9%81%D8%B1%D8%A7%D9%88%D9%84%D8%A9.jpg', '[]'),
                    (29, 'ميلك شيك فانيلا', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSNGXotAcZDNR21q7ORYlSrLsdAz8D9G4RbekCQEOCPtVsDrsvbO_PdAQnJ&s=10', '[]'),
                    (30, 'ميلك شيك بلو بيري', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQO883hjrm0pApkD-XGD-JMpcrOxW6HOHx9vII6NaWkmOFfaUWaqGNJnn-g&s=10', '[]'),
                    (31, 'ميلك شيك كورنيتو', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRg9aVvsSvI4Dj6Sh1i9cKNxdfDESLrUXYUotHm9P9V3TsEkrPbdzHeCu4&s=10', '[]'),
                    (32, 'ميلك شيك Saw', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://www.justfood.tv/UserFiles/justfood_milkshake.jpg', '[]'),
                    (33, 'موهيتو بلو بيري', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRdJlPvsTUAyayX6siyB9tOutj538J9tLn801a0eLXQk4Z1N09Ke5KmhLOK&s=10', '[]'),
                    (34, 'موهيتو أناناس', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRJUFQgn3gdH_j6rsFgzXPEpvCapTmVrpfOKHU_hMP7oTJGMm9ACEYIE7E&s=10', '[]'),
                    (35, 'موهيتو مانجا', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS8alYBQImA6ky7SLCgFxmoWI1wr6d6OEXXUrAZOeHZA1fI8FnDNb4vLkU&s=10', '[]'),
                    (36, 'موهيتو ليتشي', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTFQRIKWO2CH8f40jjNDehynvCfYF76Q2PNEqHcqFET9hyD0TW-qRevcOw&s=10', '[]'),
                    (37, 'موهيتو بطيخ', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSiJ59_KLiZVo0fbVAGggYBy5Id9jn2YSWNlsijax4QaSEPfwX4aStStrdm&s=10', '[]'),
                    (38, 'موهيتو كيوى', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ0mYmuOZzDc3-0erxJo_bv7btQjkLIaHuw89uqB7C3cJkhYVwx7rNjuhU&s=10', '[]'),
                    (39, 'موهيتو تفاح أخضر', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSbMFLRmqR0JwPwEJS9cPqNXVQWMvbuL0TW5_QaB7N1keRbYQ5Flc9LsjM&s=10', '[]'),
                    (40, 'موهيتو حوامض', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTvLGgZZrVU_9N5VayIiy-wWF7hBenUdpYNLY6-f4ZNCdKhbOchwkT9Cm6W&s=10', '[]'),
                    (41, 'موهيتو (Saw)', 4, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRcfZVuBGoFjPXq3obnfrBBOg-cMaLLbpP42JleksO5F_9ZGC1cPT7eFEUl&s=10', '[]'),
                    (42, 'XL / XL ten', 5, 7.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRWc_7nDbka3zz5NTmCaS06ihW0NOoP_7dDtriMFDDHewIIX4Tiss3o51I&s=10', '[]'),
                    (43, 'Blue / Blue day', 5, 5.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRdGsYhreoO700qzFtauorPAVph0k9KASTraPbtMumnLQDZiLYFIW2NCYM&s=10', '[]'),
                    (44, 'بفاريا', 5, 5.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSgmyJEJDW-v0IYFmY9QeoZ7EYlYyrt5CIiXHhETRYk_ExTswjbfD-blbk&s=10', '[]'),
                    (45, 'كولا / سبرايت / فانتا', 5, 5.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSHnSKA7aGM8LkfuKHxfjoi3tUfP3Pgp3DOzukNTp2PCQ&s', '[]'),
                    (46, 'مياه', 5, 5.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSuxmiFDgPmlBCs4uaEtNaWN2k_K6X0a0v3FJ_aHadgJrrMKiAZe8xHaV0&s=10', '[]'),
                    (47, 'عصير أناناس طبيعي', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRiCgtwrqCtXP1JvE5fkhcNLDB9o5u4TXsYfvfOQFZnscY-HKndoDejFU9O&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (48, 'عصير مانجا طبيعي', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRXQEw_Oj8Tko3nYpB3VrGIrdUWUGPJX3Q9TFajYtY630BoKN5ScVIpqnk&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (49, 'عصير فراولة طبيعي', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQHc5crpf3FBZWe8nF58_24zgwJfgl_wmN3JM_HfvuGxW5eUvOExeSnLU0&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (50, 'عصير ليمون ونعنع', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQUt1WlOUooknfQA3GiE2mL983AG8zuC-xMMOt6zlJwuO0O5vTMt0Jmx7M&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (51, 'عصير برتقال طبيعي', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://vid.alarabiya.net/images/2014/01/01/eb353d30-5d4e-4f88-9bda-6e8480576771/eb353d30-5d4e-4f88-9bda-6e8480576771.jpg?crop=4:3&width=1200', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (52, 'عصير رمان طبيعي', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRMI_fUAhcEaKcH6B4UVS3iDm0wfvoJcuTnq16XN3DRfogynIobCzINiMo&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (53, 'موز وحليب', 6, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ7jxxHF9A93Ox9K9BBcI0NL6abR4BKBR1E29LI80aj26LByff8ZPnOB3GZ&s=10', '[{""name"":""M"",""price"":12},{""name"":""L"",""price"":15}]'),
                    (54, 'وافل', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://img-global.cpcdn.com/recipes/5d4dd223695410dd/400x400cq80/photo.jpg', '[]'),
                    (55, 'كريب نوتيلا', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS9a7AQsVAIH5BNvYOTgXUYYmh4ajEgxeyIDdF-5AsyAgNZqCbczIszwGo&s=10', '[]'),
                    (56, 'كريب بستاشيو', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ-hrybA0O6WrrxbtgVyvmVwY2WA8XqFf04uftWvskcRtom8Q7uhHYdykc&s=10', '[]'),
                    (57, 'كريب دبي', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSdQAJkSHwkAH1iD40BJVKjvzZscMDBhps6wKXsdJE2_CK-8vay3BbbD7w2&s=10', '[]'),
                    (58, 'كريب مكس', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRBP0jbXKdL5aekHvMaclB_O2esL1efMXNRByLMpsSLmlUu7ml6T4PANdc&s=10', '[]'),
                    (59, 'فوتتشيني كريب', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS2xqS60b4zGF-RtfYFSLQy3FAMNU5vg2uhA7XRy6ble5TTZbaJJbKWU6Q&s=10', '[]'),
                    (60, 'فشافيش', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRIP0ybDurKDPGxkswXz0FZT8p9wBrB9MeXXuBwlMcnbQ6803fhhw5zpQTi&s=10', '[]'),
                    (61, 'تشيز بلو بيري', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://kitchen.sayidaty.net/uploads/small/83/833a94a72852c790cb6ced8837a531fb_w750_h500.jpg', '[]'),
                    (62, 'تشيز لوتس', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQX6i1tB96ZbRVxPJUnU2ecITKgFaAZPOyCOxWZMqwWNyo6hCwJLArj2hvU&s=10', '[]'),
                    (63, 'تشيز أوريو', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://kitchen.sayidaty.net/uploads/small/61/617cdff4706cd4d485b03ca718e5e75e_w750_h750.jpg', '[]'),
                    (64, 'تشيز بستاشيو', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcR25OTGK7pmEW9SIFmc7BfIKfBn_bUhIJV7i3XnTV1J3hnHAXrkaeHuVrw&s=10', '[]'),
                    (65, 'تشيز كيندر', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQJcjV09eEnvYSsZHJGFmvNUMbDJdWoUhPyRv96XH5w4NhezIwu-rPsnf6T&s=10', '[]'),
                    (66, 'تراميسيو', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.alweb.com/thumbs/recipes/article/fit727x484/%D8%B7%D8%B1%D9%8A%D9%82%D8%A9-%D8%B9%D9%85%D9%84-%D8%A7%D9%84%D8%AA%D9%8A%D8%B1%D8%A7%D9%85%D9%8A%D8%B3%D9%88-%D8%A8%D8%AF%D9%88%D9%8BD-%D9%83%D8%B1%D9%8A%D9%85%D8%A9.jpg', '[]'),
                    (67, 'قشطوطه', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://lordpatisserie.com/wp-content/uploads/2025/04/Lord-website-day-6-ice-cream2218-300x300.jpg.webp', '[]'),
                    (68, 'سان سبستيان', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSWWR7JPTBI9DWsC9s2QJ9SSIBdjyovrdQ1aIxjhRlVj4j7Uk2ektWpXmU&s=10', '[]'),
                    (69, 'سوفليه', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://kitchen.sayidaty.net/uploads/small/82/820d1d1d17c10b4b84ebcfe856d6e7f7_w750_h500.jpg', '[]'),
                    (70, 'كيكة الجزر', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTeOnVeDla40fopQsIg_iB4GW-SS4Wb9UnpMFEaVmy2VDgUvMGFIn-0cZA&s=10', '[]'),
                    (71, 'براونيز', 7, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRHkywJL_gJwJXCPQUVvwDR3m0uB6rGPD4a7R1mXSXXTLgUM-eE8uNYITk&s=10', '[]'),
                    (72, 'كوكيز', 7, 15.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRgBL9n-HDCS0c3jEs63avl-HmoD-b6Gi0RODNlLl9CkzK1D8lslGw3_Un5&s=10', '[]'),
                    (73, 'أرجيلة نخلة', 8, 20.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSWwYXgmY_SMRzq2DWfUhrZcOCjNYE5j2iQgELUc3yfFqGLSUdkCPGLFhHX&s=10', '[]'),
                    (74, 'تفاحتين مزايا', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSMz0BOmxdNu6qVTDdV3GFgb4lc-vSZgyo6u82_bePWdF2NqRs9Jl6daKvu&s=10', '[]'),
                    (75, 'أرجيلة لوف', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS2kUQkFeEUbsOuqIFatb4z53ByVdDmOCRfMO-Db4W9z8Q0nm-8PJZmyQ0&s=10', '[]'),
                    (76, 'أرجيلة ليمون ونعنع', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSdiKuj9LWfoiEr44VlNEN_-32nRA88zm2IQte5XoCv9PIy6AyS5JVlT84&s=10', '[]'),
                    (77, 'أرجيلة بطيخ ونعنع', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS081PxXiFNsCP_PiWqrvEjCPEQJWDoygo8O0ZIB75FYACqgB1b9Xb-l2pT&s=10', '[]'),
                    (78, 'أرجيلة بلو بيري', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQqA-PwULmHjlJ75KbZowkVu_wiK-Ica3IJcT1IBDx_vfRQKetYSF_FdQ&s=10', '[]'),
                    (79, 'خلطة شامية', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTG5IlG_a3EH1T2rpEO9BZAHCDi7xOEkwVQ_Vor_wVyP490u6aDMJ5kkYQ&s=10', '[]'),
                    (80, 'أرجيلة ساوي (Saw)', 8, 18.00, 'Pieces', '[]', 0, '{}', 'https://www.shishabox.club/cdn/shop/products/Kalyyan-Union-Hookah---Sleek-VOLT-Temno-Korichnevyy_0ed4c142-4343-42e2-9c48-61a6ee93c033.jpg?v=1677095080&width=768', '[]');", connection))
                {
                    insertProducts.ExecuteNonQuery();
                }

                using (var insertTables = new SqliteCommand(@"
                    INSERT INTO tables (number, status) VALUES 
                    (1, 'Free'), (2, 'Free'), (3, 'Free'), (4, 'Free'), 
                    (5, 'Free'), (6, 'Free'), (7, 'Free'), (8, 'Free'), 
                    (9, 'Free'), (10, 'Free'), (11, 'Free'), (12, 'Free'),
                    (13, 'Free'), (14, 'Free'), (15, 'Free'), (16, 'Free'),
                    (17, 'Free'), (18, 'Free'), (19, 'Free'), (20, 'Free'), (21, 'Free');", connection))
                {
                    insertTables.ExecuteNonQuery();
                }
            }

            // Ensure 21 standard tables exist
            using (var checkTablesCmd = new SqliteCommand("SELECT COUNT(1) FROM tables", connection))
            {
                long tableCount = Convert.ToInt64(checkTablesCmd.ExecuteScalar() ?? 0);
                if (tableCount < 21)
                {
                    for (int i = 1; i <= 21; i++)
                    {
                        using (var insertSingleTable = new SqliteCommand("INSERT OR IGNORE INTO tables (number, status) VALUES (@num, 'Free')", connection))
                        {
                            insertSingleTable.Parameters.AddWithValue("@num", i);
                            insertSingleTable.ExecuteNonQuery();
                        }
                    }
                }
            }

            // Migration: Check if OMERTA CAFE menu is loaded
            bool hasOmertaMenu = false;
            using (var checkCmd = new SqliteCommand("SELECT COUNT(1) FROM categories WHERE nameAr = '⚡ مشروبات Zero | Zero Drinks' OR nameAr LIKE '%OMERTA%'", connection))
            {
                hasOmertaMenu = Convert.ToInt32(checkCmd.ExecuteScalar() ?? 0) > 0;
            }

            if (!hasOmertaMenu)
            {
                // Clear old categories and products
                using (var clearCmd = new SqliteCommand("DELETE FROM categories; DELETE FROM products; DELETE FROM sqlite_sequence WHERE name IN ('categories', 'products');", connection))
                {
                    clearCmd.ExecuteNonQuery();
                }

                using (var insertCategories = new SqliteCommand(@"
                    INSERT INTO categories (id, nameAr, icon) VALUES 
                    (1, '☕ قائمة الإسبريسو | Espresso', 'Coffee'),
                    (2, '🥛 المشروبات الساخنة | Hot Drinks', 'Coffee'),
                    (3, '🧊 المشروبات الباردة | Cold Drinks', 'GlassWater'),
                    (4, '⚡ مشروبات Zero | Zero Drinks', 'GlassWater'),
                    (5, '🥤 ميلك شيك | Milkshake', 'GlassWater'),
                    (6, '🍹 الموهيتو | Mojito', 'GlassWater'),
                    (7, '🍧 السموذي | Smoothie', 'GlassWater'),
                    (8, '🍹 الكوكتيل | Cocktail', 'GlassWater'),
                    (9, '🍰 الحلويات الباردة | Cold Desserts', 'Cake'),
                    (10, '🥞 الحلويات الساخنة | Hot Desserts', 'Cake'),
                    (11, '💨 الأرجيلة | Shisha', 'Flame'),
                    (12, '🍝 الباستا | Pasta', 'SilverwareForkKnife'),
                    (13, '🍣 السوشي | Sushi', 'SilverwareForkKnife'),
                    (14, '🥪 السندويشات | Sandwiches', 'SilverwareForkKnife'),
                    (15, '🍔 البرغر | Burgers', 'SilverwareForkKnife'),
                    (16, '🍟 المقبلات | Appetizers', 'SilverwareForkKnife'),
                    (17, '🍕 البيتزا | Pizza', 'SilverwareForkKnife'),
                    (18, '🥗 سلاطات | Salads', 'SilverwareForkKnife'),
                    (19, '🍳 الفطور الفردي | Breakfast', 'SilverwareForkKnife'),
                    (20, '👥 الفطور الجماعي | Group Breakfast', 'SilverwareForkKnife');", connection))
                {
                    insertCategories.ExecuteNonQuery();
                }

                using (var insertProducts = new SqliteCommand(@"
                    INSERT INTO products (id, nameAr, categoryId, price, unit, modifiersJson, isArchived, recipeJson, imagePath, sizesJson) VALUES
                    (1, 'آيس أمريكانو (Iced Americano)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (2, 'آيس تي خوخ (Iced Peach Tea)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (3, 'آيس سبانيش لاتيه (Iced Spanish Latte)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/GvdWkXtn/image.png', '[]'),
                    (4, 'آيس سولتيد كراميل (Iced Salted Caramel)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSdOSfJ_wdd2kK2O7mIxzwrL-8S77wM3zm3gqVlGG8JSdCOV8MHzofWgjk&s=10', '[]'),
                    (5, 'آيس شوكليت (Iced Chocolate)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTf4ctgHB_scmo9aMECnJo3uSZ97e38xGCc20_G5ZSvtEOC4xkuK8pm4CN2&s=10', '[]'),
                    (6, 'آيس فانيلا (Iced Vanilla)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (7, 'آيس فانيلا لاتيه (Iced Vanilla Latte)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (8, 'آيس كابتشينو (Iced Cappuccino)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (9, 'آيس كراميل لاتيه (Iced Caramel Latte)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (10, 'آيس كراميل ماكياتو (Iced Caramel Macchiato)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (11, 'آيس كوفي (Iced Coffee)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/yFZ6YC9m/image.png', '[]'),
                    (12, 'آيس لاتيه (Iced Latte)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (13, 'آيس موكا (Iced Mocha)', 3, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (14, 'أرجيلة بطيخ ونعنع', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://www.fullstop-cafe.com/storage/products/K9RsAqpuYtE6wxeYkn8nfeHut.jpg', '[]'),
                    (15, 'أرجيلة بلو بيري', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://bazarmarkt.com/374209-medium_default/%D8%A3%D8%B1%D9%83%D9%8A%D9%84%D8%A9_%D8%AF%D9%8A%D9%84%D9%88%D9%83%D8%B3_%D8%B2%D9%8A%D9%86%D8%A9_%D8%B1%D9%82%D9%85__18__%D9%85%D8%B9_%D9%85%D9%84%D9%82%D8%B7_%D9%88%D8%B1%D8%A3%D8%B3_%D9%88%D8%AD%D9%85%D8%A7%D9%84%D8%A9_80_%D8%B3%D9%85.jpg', '[]'),
                    (16, 'أرجيلة تفاحتين', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://www.fullstop-cafe.com/storage/products/xbr1acqS8s1YYO5PbbWE5Kbgn.jpg', '[]'),
                    (17, 'أرجيلة تفاحتين نخلة', 11, 25.00, 'Pieces', '[]', 0, '{}', 'https://www.fullstop-cafe.com/storage/products/xbr1acqS8s1YYO5PbbWE5Kbgn.jpg', '[]'),
                    (18, 'أرجيلة خلطة شامية', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (19, 'أرجيلة روبي كراش', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (20, 'أرجيلة كاندي', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (21, 'أرجيلة لوف 66', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (22, 'أرجيلة ليدي كيلر', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (23, 'أرجيلة ليمون ونعنع', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://www.fullstop-cafe.com/storage/products/PAy1rnbPetAvTyF16kJhFEQEg.jpg', '[]'),
                    (24, 'أرجيلة نعنع مثلج', 11, 18.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/dPaNoj/90c8e107-e0ec-4a0e-ba71-e03649355374-666.66666666667x1000-1peTpc4O690B6eJqbgt9a5jQse5CIgsDmByvaWsU.png', '[]'),
                    (25, 'أصابع دجاج (6 أصابع)', 16, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (26, 'أصابع موزاريلا (5 أصابع)', 16, 14.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (27, 'أعشاب طبيعية (Herbal Tea)', 2, 4.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/LX3xwNKt/image.png', '[]'),
                    (28, 'أفوجاتو (Affogato)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/0jS5qH8y/image.png', '[]'),
                    (29, 'أفوكادو', 19, 8.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (30, 'ألبينا روزيه', 12, 23.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQLY-mVVk2do_F9TAMcpUpNiy12ZjsJavWis32MTRxFLQ0e43AfSeaqYbqp&s=10', '[]'),
                    (31, 'أمريكانو (Americano)', 1, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/S43gWLmy/image.png', '[]'),
                    (32, 'أومليت برجر', 15, 28.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1568901346375-23c9450c58cd?q=80&w=400&auto=format&fit=crop', '[{""name"":""عادي"",""price"":28},{""name"":""وجبة"",""price"":33}]'),
                    (33, 'أوميرتا سلط', 18, 20.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1512621776951-a57141f2eefd?q=80&w=400&auto=format&fit=crop', '[]'),
                    (34, 'إسبريسو دبل', 1, 7.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/KzW0Wyjf/image.png', '[]'),
                    (35, 'إسبريسو سنجل', 1, 5.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/KzW0Wyjf/image.png', '[]'),
                    (36, 'إسبريسو فريدو (Espresso Freddo)', 1, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/bjg6K0fz/image.png', '[]'),
                    (37, 'الفريدو بيتزا', 17, 28.00, 'Pieces', '[]', 0, '{}', 'https://arabicpost.net/wp-content/uploads/2021/01/istock-530840065.jpg', '[{""name"":""وسط (M)"",""price"":28},{""name"":""كبير (L)"",""price"":48}]'),
                    (38, 'بان كيك', 10, 15.00, 'Pieces', '[]', 0, '{}', 'https://www.tefal-me.com/medias/?context=bWFzdGVyfHJvb3R8MjYyMTZ8aW1hZ2UvanBlZ3xhREptTDJnNE5TOHhOamN6TkRNeE9EUXlPREU1TUM1cWNHY3xhMzI5ZWZkMWQ2Nzk1NzQ5NjA5Zjc1OTgwMGZmY2Q0ZjRkOTA0ZWU3ZjM0YWQwYzJmMWM0NWI2NjM0ZGY3MGE2', '[]'),
                    (39, 'براونيز', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/DPLg8sb3/image.png', '[]'),
                    (40, 'بطاطا', 16, 6.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[{""name"":""صغير"",""price"":6},{""name"":""كبير"",""price"":12}]'),
                    (41, 'بطاطا كيرلي', 16, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (42, 'بطاطا مع كريمة', 16, 17.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (43, 'بطاطا ودجز', 16, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (44, 'بندق لاتيه (Hazelnut Latte)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/xSL4n0zT/image.png', '[]'),
                    (45, 'بيتزا الفصول الأربعة (4 فصول)', 17, 27.00, 'Pieces', '[]', 0, '{}', 'https://i.ytimg.com/vi/Rb7IGRbCCHQ/sddefault.jpg', '[{""name"":""وسط (M)"",""price"":27},{""name"":""كبير (L)"",""price"":48}]'),
                    (46, 'بيتزا تكساس', 17, 28.00, 'Pieces', '[]', 0, '{}', 'https://dominoskw.com/cdn/shop/files/TexasBBQ29092024_1200x1200.jpg?v=1738574702', '[{""name"":""وسط (M)"",""price"":28},{""name"":""كبير (L)"",""price"":50}]'),
                    (47, 'بيتزا تونة', 17, 27.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1513104890138-7c749659a591?q=80&w=400&auto=format&fit=crop', '[{""name"":""وسط (M)"",""price"":27},{""name"":""كبير (L)"",""price"":48}]'),
                    (48, 'بيتزا سلامي (سلامة)', 17, 25.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1513104890138-7c749659a591?q=80&w=400&auto=format&fit=crop', '[{""name"":""وسط (M)"",""price"":25},{""name"":""كبير (L)"",""price"":45}]'),
                    (49, 'بيتزا مارجريتا', 17, 23.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1513104890138-7c749659a591?q=80&w=400&auto=format&fit=crop', '[{""name"":""وسط (M)"",""price"":23},{""name"":""كبير (L)"",""price"":42}]'),
                    (50, 'بيتزا نقانق', 17, 25.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRzhmIzrMg1r_f_UE41eNkK0x9HdtUi2P14yEmXZ0utEXK5fVcg7SX2obs&s=10', '[{""name"":""وسط (M)"",""price"":25},{""name"":""كبير (L)"",""price"":45}]'),
                    (51, 'تايلندي', 14, 23.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQN6Paz-OUL0j3flOxACcZ9OAaeRmDKm5EyQsMrYrb1VVehcZ1AWB5gF98&s=10', '[{""name"":""ساندويش"",""price"":23},{""name"":""وجبة"",""price"":28}]'),
                    (52, 'تبولة', 18, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRgDHJgSR05Ooxvr0A8F_75vsnPRT-zYuZcaX7d6m1kvf1Os-FoRSZURHU&s=10', '[]'),
                    (53, 'ترافيلز', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/TBY1k6pm/image.png', '[]'),
                    (54, 'تريليتشي', 9, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/PGY04r9r/image.png', '[]'),
                    (55, 'تشكن برجر', 15, 23.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcShfWTZGvpmAV8Im-aiwICi7ymSho2nTKHMP-F9oLZk0unvvw52AZTcdhc&s=10', '[{""name"":""عادي"",""price"":23},{""name"":""وجبة"",""price"":28}]'),
                    (56, 'تشيز بيف', 15, 27.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTz89chfKl0zgqbz97cTWMXA2x1OzBpSOzivX5cRCSPSA1b2yL4mUpeiYfF&s=10', '[{""name"":""عادي"",""price"":27},{""name"":""وجبة"",""price"":32}]'),
                    (57, 'تشيز كيك دائري كامل', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1606313564200-e75d5e30476c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (58, 'تشيز كيك شريحة', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1606313564200-e75d5e30476c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (59, 'تشيز كيك مشكل صغير', 9, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/bMsd0Z28/image.png', '[]'),
                    (60, 'تونة', 18, 15.00, 'Pieces', '[]', 0, '{}', 'https://img.youm7.com/ArticleImgs/2017/6/23/84512-%D8%B7%D8%B1%D9%8A%D9%82%D8%A9-%D8%B9%D9%85%D9%84-%D8%B3%D9%84%D8%B7%D8%A9%D8%A7-%D9%84%D8%AA%D9%88%D9%86%D8%A91.jpeg', '[]'),
                    (61, 'تيراميسو', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1587314168485-3236d6710814?q=80&w=400&auto=format&fit=crop', '[]'),
                    (62, 'جبنة مقلية', 19, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ytimg.com/vi/VhQ7bqeP4MI/maxresdefault.jpg', '[]'),
                    (63, 'جرجير', 18, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTi48opWsSZlTxiNUeu2a28KDHn64ApHwbVyksMfcQp0ZFznE_t51qPn9RM&s=10', '[]'),
                    (64, 'جوردن بلو برجر', 15, 28.00, 'Pieces', '[]', 0, '{}', 'https://easiestchoice.com/wp-content/uploads/2023/11/47FC8AF72B6D11AED313C5EFF71D41BA-1-430x430.webp', '[{""name"":""عادي"",""price"":28},{""name"":""وجبة"",""price"":33}]'),
                    (65, 'حلقات بصل (6 حلقات)', 16, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (66, 'حلومي', 18, 20.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQjH-CPCAPSwkDX8sCDtZqRk-Fl7XTs3XetA6Wel-V8uudTLslEF7r5F_6y&s=10', '[]'),
                    (67, 'حمص', 19, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[{""name"":""صغير"",""price"":7},{""name"":""كبير"",""price"":12}]'),
                    (68, 'حمص مع لحمة', 19, 20.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (69, 'خبز بالثوم', 16, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (70, 'دوناتس', 9, 6.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1551024601-bec78aea704b?q=80&w=400&auto=format&fit=crop', '[]'),
                    (71, 'دوناتس محشي', 9, 8.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1551024601-bec78aea704b?q=80&w=400&auto=format&fit=crop', '[]'),
                    (72, 'رافيلو كيك', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1587314168485-3236d6710814?q=80&w=400&auto=format&fit=crop', '[]'),
                    (73, 'زعتر', 19, 5.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (74, 'زنجر', 14, 21.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ4OnrWjY4FwNcrylNHSMgu2AV6G82rvVvGFmWTkZ19JlkJhPKiDu1cdJs&s=10', '[{""name"":""ساندويش"",""price"":21},{""name"":""وجبة"",""price"":26}]'),
                    (75, 'سان سيباستيان', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1606313564200-e75d5e30476c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (76, 'سبانيش لاتيه (Spanish Latte)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (77, 'سبيشل برجر', 15, 35.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1568901346375-23c9450c58cd?q=80&w=400&auto=format&fit=crop', '[{""name"":""عادي"",""price"":35},{""name"":""وجبة"",""price"":40}]'),
                    (78, 'سحلب (Sahlab)', 2, 6.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/fGQ1JpXv/image.png', '[]'),
                    (79, 'سمبوسك (5 حبات)', 16, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (80, 'سموذي أناناس', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRqUfQJ_bKWYVZsny2FSCT2GCY8YL9Gd-lXII8YbDhOUFkfKL-8C9tzV1Gh&s=10', '[]'),
                    (81, 'سموذي باشن فروت', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/zHNJvnhp/image.png', '[]'),
                    (82, 'سموذي برتقال', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/s9YgxR9p/image.png', '[]'),
                    (83, 'سموذي بطيخ', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/R8cK80s/image.png', '[]'),
                    (84, 'سموذي بلو بيري', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTzhsFuAqMraEH9pDQatLJVfd4tI7A1zf9NCgB6BxF45-qvZom1x9hSmMw7&s=10', '[]'),
                    (85, 'سموذي بينا كولادا', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1546173159-315724a31696?q=80&w=400&auto=format&fit=crop', '[]'),
                    (86, 'سموذي رازبيري', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRJn0IA4SL4tARCr5NxOSSePBT02MPWw878eR-krGZKuTS391rGFNFACwMW&s=10', '[]'),
                    (87, 'سموذي فراولة', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTpRzvJzo34ed59AOmIbf3xA6Qeafr3f97JVtmk0b2T8vtUXfwKzf0SZWs&s=10', '[]'),
                    (88, 'سموذي كيوي', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/cH27DqT/image.png', '[]'),
                    (89, 'سموذي ليمون', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ3Iz0NmY2fM-RWUQ_fhF7hrQucsROQEC3hposIJz6JE0OE4bQmUlUaKE7k&s=10', '[]'),
                    (90, 'سموذي ليمون ونعنع', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSHVCkoh3X-LbkQwBG6mf7K9_lDM0JKodd3GDEvIL21V6uQIYQcCs0KzKh1&s=10', '[]'),
                    (91, 'سموذي مانجا', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1621506289937-a8e4df240d0b?q=80&w=400&auto=format&fit=crop', '[]'),
                    (92, 'سموذي ميكس بيري', 7, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1553530666-ba11a7da3888?q=80&w=400&auto=format&fit=crop', '[]'),
                    (93, 'سوشي خضار', 13, 28.00, 'Pieces', '[]', 0, '{}', 'https://i.ytimg.com/vi/2N9eHtGWsKw/maxresdefault.jpg', '[]'),
                    (94, 'سوشي سبشل', 13, 35.00, 'Pieces', '[]', 0, '{}', 'https://img.ananinja.com/media/ninja-catalog-42/restaurants/bazk32c72pupl8s3x4l499iu8x39/675171c0f51bad3dc54b1f31.jpg?w=1080&q=75', '[]'),
                    (95, 'سوشي سلطعون', 13, 32.00, 'Pieces', '[]', 0, '{}', 'https://cdn.mafrservices.com/pim-content/QAT/media/product/1094769/1783843800/1094769_main.jpg?im=Resize=376', '[]'),
                    (96, 'سوشي سلمون', 13, 38.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTCZo7Bd1u-atEzsQV-rj-fTdJtHNrdhqflS3bc2nZ5S_vZwYtp-FKUqMuD&s=10', '[]'),
                    (97, 'سوفليه بارد', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQeAABtcK5mTAXrmKWBAgzuE02KJ_2vhEWefZzO_dUK00RF-ZgxI08aF_8&s=10', '[]'),
                    (98, 'سوفليه ساخن', 10, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/Tqd7sVX8/image.png', '[]'),
                    (99, 'سولتيد كراميل (Salted Caramel)', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541167760496-1628856ab772?q=80&w=400&auto=format&fit=crop', '[]'),
                    (100, 'سويس رول', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1578985545062-69928b1d9587?q=80&w=400&auto=format&fit=crop', '[]'),
                    (101, 'سيزر', 18, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRrlCrfTSw449920MjENUU6eGP1AJVxcQsS95XGW-V9MTQiKDTYOEsJ_g8W&s=10', '[{""name"":""سادة"",""price"":13},{""name"":""مع دجاج"",""price"":20}]'),
                    (102, 'شاورما', 14, 20.00, 'Pieces', '[]', 0, '{}', 'https://shawarmaclassic.com/wp-content/uploads/2025/08/%D8%B4%D8%A7%D9%88%D8%B1%D9%85%D8%A7-%D8%B5%D8%A7%D8%AC.jpg', '[{""name"":""ساندويش"",""price"":20},{""name"":""وجبة"",""price"":25}]'),
                    (103, 'شاورما سلط', 18, 18.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQ_n-iZJB5PVDaBsnepHzgY0HVQ48v8ejeCuVTReFvNPW1Mzk-Jo4nZLwvX&s=10', '[]'),
                    (104, 'شاي (Tea)', 2, 4.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1576092768241-dec231879fc3?q=80&w=400&auto=format&fit=crop', '[]'),
                    (105, 'شاي بالحليب (Tea with Milk)', 2, 5.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/BKzr1h3j/image.png', '[]'),
                    (106, 'شاي لاتيه (Chai Latte)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/yFDXbT48/image.png', '[]'),
                    (107, 'شكشوكة', 19, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (108, 'عجة', 19, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (109, 'عصير أناناس طبيعي', 3, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/nMn4cG28/image.png', '[]'),
                    (110, 'عصير باشن فروت طبيعي', 3, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/HDrJFV6J/image.png', '[]'),
                    (111, 'عصير فراولة طبيعي', 3, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/NgrQKsTk/image.png', '[]'),
                    (112, 'عصير مانجا طبيعي', 3, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/7dgf6vLg/image.png', '[]'),
                    (113, 'فانيلا لاتيه (Vanilla Latte)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (114, 'فتوش', 18, 15.00, 'Pieces', '[]', 0, '{}', 'https://kitchen.sayidaty.net/uploads/small/b3/b37d14c228c1f4120a3d0cf35e6ada70_w750_h750.jpg', '[]'),
                    (115, 'فرنش بندق (French Hazelnut)', 2, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/mCRH5mWr/image.png', '[]'),
                    (116, 'فرنش فانيلا (French Vanilla)', 2, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/mCRH5mWr/image.png', '[]'),
                    (117, 'فشافيش', 10, 15.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRIP0ybDurKDPGxkswXz0FZT8p9wBrB9MeXXuBwlMcnbQ6803fhhw5zpQTi&s=10', '[]'),
                    (118, 'فطور أوميرتا (لشخصين)', 20, 50.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (119, 'فلات وايت (Flat White)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (120, 'فلافل (6 حبات)', 19, 5.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (121, 'فوتوتشيني أنطونيو', 12, 28.00, 'Pieces', '[]', 0, '{}', 'https://cdn.al-ain.com/lg/images/2019/2/11/133-034107-fettucine-alfredo-pasta-recipe-italy-2.jpeg', '[]'),
                    (122, 'فوتوتشيني الفريدو', 12, 23.00, 'Pieces', '[]', 0, '{}', 'https://cdn.al-ain.com/lg/images/2019/2/11/133-034109-fettucine-alfredo-pasta-recipe-italy-9.jpeg', '[]'),
                    (123, 'كابتشينو (Cappuccino)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (124, 'كافيه لاتيه (Caffè Latte)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (125, 'كافيه موكا (Caffè Mocha)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (126, 'كبة صحن (3 حبات)', 16, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (127, 'كراب', 18, 18.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1512621776951-a57141f2eefd?q=80&w=400&auto=format&fit=crop', '[]'),
                    (128, 'كرات بطاطا', 16, 12.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541592106381-b31e9677c0e5?q=80&w=400&auto=format&fit=crop', '[]'),
                    (129, 'كراميل فرابتشينو (Caramel Frappuccino)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRxQyi1lDaTgYUMGrSb742gDbN-z6sK91sB6IKy89_gZCS9OITQ0xmrKew&s=10', '[]'),
                    (130, 'كراميل ماكياتو (Caramel Macchiato)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/8gTnNLty/image.png', '[]'),
                    (131, 'كرسبي برجر', 15, 23.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcShSbUfBQ3PuI3sWQBsJs3_PHKklP8-2rmdgrrOrx0mXEhutVNvxTOCGgw&s=10', '[{""name"":""عادي"",""price"":23},{""name"":""وجبة"",""price"":28}]'),
                    (132, 'كريب (Crepe)', 10, 20.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS9a7AQsVAIH5BNvYOTgXUYYmh4ajEgxeyIDdF-5AsyAgNZqCbczIszwGo&s=10', '[]'),
                    (133, 'كساديا', 14, 25.00, 'Pieces', '[]', 0, '{}', 'https://kitchen.sayidaty.net/uploads/small/a7/a74b1a44fc6c67ee4f874a02ae10f2a7_w750_h750.jpg', '[{""name"":""ساندويش"",""price"":25},{""name"":""وجبة"",""price"":30}]'),
                    (134, 'كعكة باونتي', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/VYgbqW0g/image.png', '[]'),
                    (135, 'كعكة دبي', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/B2nMGKBX/image.png', '[]'),
                    (136, 'كعكة كرنشي', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/Dg70rc5G/image.png', '[]'),
                    (137, 'كلاسيك بيف', 15, 25.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1568901346375-23c9450c58cd?q=80&w=400&auto=format&fit=crop', '[{""name"":""عادي"",""price"":25},{""name"":""وجبة"",""price"":30}]'),
                    (138, 'كورتادو (Cortado)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RkFM1GZP/image.png', '[]'),
                    (139, 'كوكتيل بوظة مكسرات', 8, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/G3RRzHqw/image.png', '[]'),
                    (140, 'كوكتيل بينا كولادا', 8, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/GQxjK9D1/image.png', '[]'),
                    (141, 'كوكتيل سادة', 8, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/QFqjT3QJ/image.png', '[]'),
                    (142, 'كوكتيل فخفخينا', 8, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/QFqjT3QJ/image.png', '[]'),
                    (143, 'كوكتيل فراولة بالحليب', 8, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/KzX66FKw/image.png', '[]'),
                    (144, 'كوكتيل موز بالحليب', 8, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/r2F52Ndh/image.png', '[]'),
                    (145, 'كوكيز', 10, 6.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/8g6c0WPK/image.png', '[]'),
                    (146, 'كوكيز كيك', 10, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/BVj64cWT/image.png', '[]'),
                    (147, 'كون بانا (Con Panna)', 1, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/sdY1FTS4/image.png', '[]'),
                    (148, 'كيك ريد فيلفت', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1606313564200-e75d5e30476c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (149, 'كيك ماتيلدا', 9, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1606313564200-e75d5e30476c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (150, 'كيكة العسل', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://cdn.shopify.com/s/files/1/0626/6165/6762/files/a__Honey-Cake-Medovik-9-Edit_480x480.webp?v=1671794669', '[]'),
                    (151, 'لازانيا خضار', 12, 25.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcR3WWFcDoFKdmjFb_ILHmK6WD-VaR_ldC51ezUrtdGvQ0jkZE8ziORb6DM&s=10', '[]'),
                    (152, 'لازانيا مع لحمة', 12, 32.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSz8ErZQkeO9mgNl_67d6W53NwYc6cfFDtkdQ5kta9jm6GS28cd5TSife1y&s=10', '[]'),
                    (153, 'لبنة', 19, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (154, 'لبنة كرات', 19, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (155, 'ما فن شوكولاتة', 10, 13.00, 'Pieces', '[]', 0, '{}', 'https://storage.googleapis.com/tm-zopsmart-uploads/320/20210907/380321_1-20210907-060154.png', '[]'),
                    (156, 'ماكياتو (Macchiato)', 1, 7.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/NqQSK7n/image.png', '[]'),
                    (157, 'مرتديلا', 19, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (158, 'مسحب', 14, 20.00, 'Pieces', '[]', 0, '{}', 'https://static.aljamila.com/styles/1100x732/public/2023-11/3031E9AA-6420-46A1-97A0-C06EBD634AAC.jpeg?h=82f92a78', '[{""name"":""ساندويش"",""price"":20},{""name"":""وجبة"",""price"":25}]'),
                    (159, 'مكسيكي', 14, 20.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQU2OJ1nDmD863ay0uvO_8Q7XqaLEU5SuK4diqm-ALmEl5TCXPHHXPMaDum&s=10', '[{""name"":""ساندويش"",""price"":20},{""name"":""وجبة"",""price"":25}]'),
                    (160, 'مناقيش جبنة', 19, 15.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (161, 'مناقيش زعتر', 19, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1533089860892-a7c6f0a88666?q=80&w=400&auto=format&fit=crop', '[]'),
                    (162, 'موس شوكليت كيك', 9, 17.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/BVP4p0MC/image.png', '[]'),
                    (163, 'موكا (Mocha)', 1, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/bjw7pwj1/image.png', '[]'),
                    (164, 'موهيتو أناناس (Pineapple)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1556881286-fc6915169721?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (165, 'موهيتو بابل جم (Bubble Gum)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/1Jh92byV/image.png', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (166, 'موهيتو باشن فروت (Passion Fruit)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1546173159-315724a31696?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (167, 'موهيتو بطيخ (Watermelon)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcQxpiaQcJULqLtUvHNHjZTVfpoiYin2LjtAt0mSiutHWQP097fxekY5EG7C&s=10', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (168, 'موهيتو بلاك دايموند (Black Diamond)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://menus.balconycafesa.com/storage/photos/5fa5a755d75667056ebd2bda0e77946d.png', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (169, 'موهيتو بلو أنجل (Blue Angel)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/wF3b6Whd/image.png', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (170, 'موهيتو بلو بيري (Blueberry)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/wF3b6Whd/image.png', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (171, 'موهيتو بلو كوراساو (Blue Curacao)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/1Jh92byV/image.png', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (172, 'موهيتو جرينادين (Grenadine)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1497534446932-c925b458314e?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (173, 'موهيتو خوخ (Peach)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1536935338788-846bb9981813?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (174, 'موهيتو فراولة (Strawberry)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1497534446932-c925b458314e?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (175, 'موهيتو كرز (Cherry)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1514362545857-3bc16c4c7d1b?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (176, 'موهيتو كيوي (Kiwi)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1536935338788-846bb9981813?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (177, 'موهيتو ليتشي (Lychee)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1514362545857-3bc16c4c7d1b?q=80&w=400&auto=format&fit=crop', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (178, 'موهيتو ميكس بيري (Mixed Berries)', 6, 10.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTXzUQyjATHPKYt-2HdenkYPMxfD4lFC_DkHYPU9P0a2injhroz810BFug&s=10', '[{""name"":""صودا"",""price"":10},{""name"":""سبرايت"",""price"":10},{""name"":""بلو"",""price"":10},{""name"":""XL"",""price"":12}]'),
                    (179, 'ميلك شيك أوريو (Oreo)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTBdQuVEWxMwX-gKlA8JPAu_6ljwAHAZHyLzNZAsk2QuNKe9A_lTM2kxyeC&s=10', '[]'),
                    (180, 'ميلك شيك إسبريسو (Espresso)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRKgc_Mov3dnCp4RTl_MWfpX-MGmsS6P912c6PCgOf4Sw&s', '[]'),
                    (181, 'ميلك شيك بابل جم (Bubble Gum)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1572490122747-3968b75cc699?q=80&w=400&auto=format&fit=crop', '[]'),
                    (182, 'ميلك شيك بستاشيو (Pistachio)', 5, 15.00, 'Pieces', '[]', 0, '{}', 'https://firebasestorage.googleapis.com/v0/b/menu-builder-saas.firebasestorage.app/o/meals%2FtpWzNN6zIZfn5yCFlxPa%2F1774756620481.png?alt=media&token=7f69cc9e-8b26-4321-87ba-6844210a7700', '[]'),
                    (183, 'ميلك شيك بلو أنجل (Blue Angel)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/C5kfY05M/image.png', '[]'),
                    (184, 'ميلك شيك بلو بيري (Blueberry)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/ym54PvbZ/image.png', '[]'),
                    (185, 'ميلك شيك بيجلا (Begla)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1572490122747-3968b75cc699?q=80&w=400&auto=format&fit=crop', '[]'),
                    (186, 'ميلك شيك سيريلاك (Cerelac)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/vvs8vqqY/image.png', '[]'),
                    (187, 'ميلك شيك فراولة (Strawberry)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1579954115545-a95591f28bfc?q=80&w=400&auto=format&fit=crop', '[]'),
                    (188, 'ميلك شيك كوتن كاندي (Cotton Candy)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/JwpFVLJt/image.png', '[]'),
                    (189, 'ميلك شيك كورنيتو (Cornetto)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRg9aVvsSvI4Dj6Sh1i9cKNxdfDESLrUXYUotHm9P9V3TsEkrPbdzHeCu4&s=10', '[]'),
                    (190, 'ميلك شيك لوتس (Lotus)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTXPNSbOLRuaKeOvhtsOViesefYIFrLOn65iN5znLskOAZ2ueY8xKotvUM&s=10', '[]'),
                    (191, 'ميلك شيك ماتشا (Matcha)', 5, 15.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/TxTnL2hq/image.png', '[]'),
                    (192, 'ميلك شيك نوتيلا (Nutella)', 5, 13.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/QvGkFrqS/image.png', '[]'),
                    (193, 'ميني بان كيك', 10, 15.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcS6bLOxsgW5m1voUwIrV6hCUk7KCV9GKozCW4sLEfJlTAabZJJaCEgSZQE&s=10', '[]'),
                    (194, 'نسكافيه (Nescafé)', 2, 8.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1541167760496-1628856ab772?q=80&w=400&auto=format&fit=crop', '[]'),
                    (195, 'نودلز', 12, 20.00, 'Pieces', '[]', 0, '{}', 'https://cdn.salla.sa/RAPoez/cdedf1a2-112b-439c-9bb0-342944414d5d-1000x859.61123110151-bewIC4HY8dcEQOG8Vx2XcxJDCD3E5W5XVsVtrxqL.png', '[]'),
                    (196, 'نودلز مع دجاج', 12, 25.00, 'Pieces', '[]', 0, '{}', 'https://api.americangarden.us/wp-content/uploads/2024/02/chicken-noodles-1.jpg', '[]'),
                    (197, 'هالابينو بيف', 15, 27.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRP5FK62hsgiKtvNBLEzJL_cyLD0Xs5f9WqbAAIXoAH6Tg_ZX9dVH3OeCwy&s=10', '[{""name"":""عادي"",""price"":27},{""name"":""وجبة"",""price"":32}]'),
                    (198, 'هوت أوريو (Oreo Hot Drink)', 2, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/CStW8WF/image.png', '[]'),
                    (199, 'هوت بستاشيو (Hot Pistachio)', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/STbTsTW/image.png', '[]'),
                    (200, 'هوت سيريلاك (Hot Cerelac)', 2, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/SwjCqM4L/image.png', '[]'),
                    (201, 'هوت شوكليت (Hot Chocolate)', 2, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/fd2353J9/image.png', '[]'),
                    (202, 'هوت شوكليت إيطالي (Italian Hot Chocolate)', 2, 12.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/Xx7qZWcC/image.png', '[]'),
                    (203, 'هوت لوتس (Lotus Hot Drink)', 2, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/HL09crms/image.png', '[]'),
                    (204, 'هوت نوتيلا (Nutella Hot Drink)', 2, 10.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/27FMb5kf/image.png', '[]'),
                    (205, 'وايت صوص', 14, 22.00, 'Pieces', '[]', 0, '{}', 'https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcTeVv_C-qacXqOn4OLAhQZqv-GErZ-pyYyh8JOx2D4-0xMhSQYAPwXqV9fB&s=10', '[{""name"":""ساندويش"",""price"":22},{""name"":""وجبة"",""price"":27}]'),
                    (206, 'وايت صوص بيف', 15, 28.00, 'Pieces', '[]', 0, '{}', 'https://res.cloudinary.com/dcajmvx30/image/upload/v1779286405/pos_products/qb15pixycg8behirrayx.jpg', '[{""name"":""عادي"",""price"":28},{""name"":""وجبة"",""price"":33}]'),
                    (207, 'XL زيرو (XL Zero)', 4, 6.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1622543925917-763c34d1a86e?q=80&w=400&auto=format&fit=crop', '[]'),
                    (208, 'Blu زيرو (Blu Zero)', 4, 6.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1551024709-8f23befc6f87?q=80&w=400&auto=format&fit=crop', '[]'),
                    (209, 'كوكاكولا زيرو (Coca-Cola Zero)', 4, 5.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1622483767028-3f66f32aef97?q=80&w=400&auto=format&fit=crop', '[]'),
                    (210, 'مشروب Vida Yuzu', 4, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1513558161293-cdaf765ed2fd?q=80&w=400&auto=format&fit=crop', '[]'),
                    (211, 'Vida Original Citrus', 4, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1534353473418-4cfa6c56fd38?q=80&w=400&auto=format&fit=crop', '[]'),
                    (212, 'Vida Apple', 4, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1570831739435-660143a4e5d0?q=80&w=400&auto=format&fit=crop', '[]'),
                    (213, 'Vida Minty Lime', 4, 7.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1513558161293-cdaf765ed2fd?q=80&w=400&auto=format&fit=crop', '[]'),
                    (214, 'أناناس زيرو (Pineapple Zero)', 4, 6.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/nMn4cG28/image.png', '[]'),
                    (215, 'مانجا زيرو (Mango Zero)', 4, 6.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/7dgf6vLg/image.png', '[]'),
                    (216, 'فراولة زيرو (Strawberry Zero)', 4, 6.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/NgrQKsTk/image.png', '[]'),
                    (217, 'مسفلورا زيرو (Passion Fruit Zero)', 4, 7.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/HDrJFV6J/image.png', '[]'),
                    (218, 'آيس كوفي بدون سكر (Iced Coffee Zero)', 4, 8.00, 'Pieces', '[]', 0, '{}', 'https://images.unsplash.com/photo-1517701604599-bb29b565090c?q=80&w=400&auto=format&fit=crop', '[]'),
                    (219, 'فانيلا لاتيه زيرو (Vanilla Latte Zero)', 4, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/RnSbXSS/image.png', '[]'),
                    (220, 'كراميل لاتيه زيرو (Caramel Latte Zero)', 4, 8.00, 'Pieces', '[]', 0, '{}', 'https://i.ibb.co/8gTnNLty/image.png', '[]');", connection))
                {
                    insertProducts.ExecuteNonQuery();
                }
            }
        }

        #region User Queries
        public static User? Authenticate(string pin)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, username, pin, role, rating, evaluationNotes FROM users WHERE pin = @pin", connection))
                {
                    cmd.Parameters.AddWithValue("@pin", pin);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new User
                            {
                                Id = reader.GetInt32(0),
                                Username = reader.GetString(1),
                                Pin = reader.GetString(2),
                                Role = reader.GetString(3),
                                Rating = reader.IsDBNull(4) ? 5.0 : reader.GetDouble(4),
                                EvaluationNotes = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
                            };
                        }
                    }
                }
            }
            return null;
        }

        public static List<User> GetUsers()
        {
            var list = new List<User>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, username, pin, role, rating, evaluationNotes FROM users", connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new User
                        {
                            Id = reader.GetInt32(0),
                            Username = reader.GetString(1),
                            Pin = reader.GetString(2),
                            Role = reader.GetString(3),
                            Rating = reader.IsDBNull(4) ? 5.0 : reader.GetDouble(4),
                            EvaluationNotes = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
                        });
                    }
                }
            }
            return list;
        }

        public static void SaveUser(User user)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = user.Id == 0 
                    ? "INSERT INTO users (username, pin, role, rating, evaluationNotes) VALUES (@username, @pin, @role, @rating, @notes)" 
                    : "UPDATE users SET username = @username, pin = @pin, role = @role, rating = @rating, evaluationNotes = @notes WHERE id = @id";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    if (user.Id != 0)
                    {
                        cmd.Parameters.AddWithValue("@id", user.Id);
                    }
                    cmd.Parameters.AddWithValue("@username", user.Username);
                    cmd.Parameters.AddWithValue("@pin", user.Pin);
                    cmd.Parameters.AddWithValue("@role", user.Role);
                    cmd.Parameters.AddWithValue("@rating", user.Rating);
                    cmd.Parameters.AddWithValue("@notes", (object?)user.EvaluationNotes ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public static void UpdateUserEvaluation(int userId, double rating, string notes)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("UPDATE users SET rating = @rating, evaluationNotes = @notes WHERE id = @id", connection))
                {
                    cmd.Parameters.AddWithValue("@id", userId);
                    cmd.Parameters.AddWithValue("@rating", rating);
                    cmd.Parameters.AddWithValue("@notes", (object?)notes ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public static void DeleteUser(int userId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("DELETE FROM users WHERE id = @id", connection))
                {
                    cmd.Parameters.AddWithValue("@id", userId);
                    cmd.ExecuteNonQuery();
                }
            }
        }
        #endregion

        #region Categories
        public static List<Category> GetCategories()
        {
            var list = new List<Category>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, nameAr, icon, isArchived, imagePath FROM categories WHERE isArchived = 0 ORDER BY CASE WHEN nameAr LIKE '%ثلاج%' THEN 0 ELSE 1 END, id ASC", connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Category
                        {
                            Id = reader.GetInt32(0),
                            NameAr = reader.GetString(1),
                            Icon = reader.GetString(2),
                            IsArchived = reader.GetInt32(3) == 1,
                            ImagePath = reader.IsDBNull(4) ? null : reader.GetString(4)
                        });
                    }
                }
            }
            return list;
        }

        public static void SaveCategory(Category cat)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long catId = cat.Id;
                        string sql = cat.Id == 0 
                            ? "INSERT INTO categories (nameAr, icon, isArchived, imagePath) VALUES (@name, @icon, @archived, @imagePath); SELECT last_insert_rowid();" 
                            : "UPDATE categories SET nameAr = @name, icon = @icon, isArchived = @archived, imagePath = @imagePath WHERE id = @id";
                        using (var cmd = new SqliteCommand(sql, connection, transaction))
                        {
                            if (cat.Id != 0)
                            {
                                cmd.Parameters.AddWithValue("@id", cat.Id);
                            }
                            cmd.Parameters.AddWithValue("@name", cat.NameAr);
                            cmd.Parameters.AddWithValue("@icon", cat.Icon);
                            cmd.Parameters.AddWithValue("@archived", cat.IsArchived ? 1 : 0);
                            cmd.Parameters.AddWithValue("@imagePath", (object?)cat.ImagePath ?? DBNull.Value);
                            
                            if (cat.Id == 0)
                            {
                                catId = (long)(cmd.ExecuteScalar() ?? 0L);
                                cat.Id = (int)catId;
                            }
                            else
                            {
                                cmd.ExecuteNonQuery();
                            }
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void EnsureFridgeDrinksCategoryAndProducts(SqliteConnection? existingConnection = null)
        {
            void ExecuteSeeding(SqliteConnection connection)
            {
                int categoryId = 0;
                // 1. Check or Insert "مشروبات ثلاجة"
                using (var checkCatCmd = new SqliteCommand("SELECT id FROM categories WHERE nameAr LIKE '%مشروبات ثلاجة%' OR nameAr LIKE '%مشروبات ثلاجه%' LIMIT 1", connection))
                {
                    var res = checkCatCmd.ExecuteScalar();
                    if (res != null && res != DBNull.Value)
                    {
                        categoryId = Convert.ToInt32(res);
                    }
                }

                if (categoryId == 0)
                {
                    using (var insertCatCmd = new SqliteCommand(@"
                        INSERT INTO categories (nameAr, icon, isArchived, imagePath) 
                        VALUES ('مشروبات ثلاجة', 'Fridge', 0, 'https://www.nicepng.com/png/full/537-5374648_plastic-bottle-clipart-fizzy-drinks-plastic-bottle-png.png');
                        SELECT last_insert_rowid();", connection))
                    {
                        categoryId = Convert.ToInt32(insertCatCmd.ExecuteScalar());
                    }
                }

                // 2. Define the 7 products with their images, prices, and sizes
                var fridgeProducts = new[]
                {
                    new
                    {
                        Name = "مي",
                        BasePrice = 2.0,
                        Sizes = new[] { new ProductSize { Name = "صغير", Price = 2.0 }, new ProductSize { Name = "كبير", Price = 4.0 } },
                        ImageUrl = "https://www.nicepng.com/png/full/537-5374648_plastic-bottle-clipart-fizzy-drinks-plastic-bottle-png.png"
                    },
                    new
                    {
                        Name = "كولا مشكل",
                        BasePrice = 4.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 4.0 }, new ProductSize { Name = "مع ثلج", Price = 5.0 } },
                        ImageUrl = "https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcRa_khCNT7ERKIMLJc_9AT26uMhvmSTz4x_Q61Z48IQDA&s=10"
                    },
                    new
                    {
                        Name = "بلو داي",
                        BasePrice = 5.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 5.0 }, new ProductSize { Name = "مع ثلج", Price = 7.0 } },
                        ImageUrl = "https://dokkanplus.com/storage/product/E0DwL01zrzfUXBwxglJvU45ahYK1usQkTS0r8p1L.png"
                    },
                    new
                    {
                        Name = "بلو",
                        BasePrice = 5.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 5.0 }, new ProductSize { Name = "مع ثلج", Price = 7.0 } },
                        ImageUrl = "https://dokkanplus.com/storage/product/wInZPnlSfDYgRYTF0dPsqtgu2BlvNYgvFvwptnYW.jpg"
                    },
                    new
                    {
                        Name = "بلو نعنع",
                        BasePrice = 5.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 5.0 }, new ProductSize { Name = "مع ثلج", Price = 7.0 } },
                        ImageUrl = "https://dokkanplus.com/storage/product/VrhwIv5DKxdyf5LNeDUkLnPj2JelFDkX3u0MgQQy.jpg"
                    },
                    new
                    {
                        Name = "اكس ال",
                        BasePrice = 6.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 6.0 }, new ProductSize { Name = "مع ثلج", Price = 8.0 } },
                        ImageUrl = "https://encrypted-tbn0.gstatic.com/images?q=tbn:ANd9GcSE330qseYX0wKQPqYqOAh35JPm-H_a2nKee2CJuVlyWEs__995pIhoP7Q&s=10"
                    },
                    new
                    {
                        Name = "صودا",
                        BasePrice = 3.0,
                        Sizes = new[] { new ProductSize { Name = "عادي", Price = 3.0 }, new ProductSize { Name = "مع ثلج", Price = 5.0 } },
                        ImageUrl = "https://dokkanplus.com/storage/product/vZpCmfxiFlct0ALlhIxljlpnxT2Nh3mFvErGICOD.jpg"
                    }
                };

                foreach (var p in fridgeProducts)
                {
                    string sizesJson = System.Text.Json.JsonSerializer.Serialize(p.Sizes);
                    string modsJson = System.Text.Json.JsonSerializer.Serialize(new[] { "مع ثلج", "بدون ثلج", "ليمون إضافي" });

                    int existingProdId = 0;
                    using (var checkProdCmd = new SqliteCommand("SELECT id FROM products WHERE nameAr = @name LIMIT 1", connection))
                    {
                        checkProdCmd.Parameters.AddWithValue("@name", p.Name);
                        var pres = checkProdCmd.ExecuteScalar();
                        if (pres != null && pres != DBNull.Value)
                        {
                            existingProdId = Convert.ToInt32(pres);
                        }
                    }

                    if (existingProdId == 0)
                    {
                        using (var insertCmd = new SqliteCommand(@"
                            INSERT INTO products (nameAr, categoryId, price, unit, modifiersJson, isArchived, recipeJson, imagePath, sizesJson)
                            VALUES (@name, @catId, @price, 'Pieces', @mods, 0, '{}', @imagePath, @sizesJson)", connection))
                        {
                            insertCmd.Parameters.AddWithValue("@name", p.Name);
                            insertCmd.Parameters.AddWithValue("@catId", categoryId);
                            insertCmd.Parameters.AddWithValue("@price", p.BasePrice);
                            insertCmd.Parameters.AddWithValue("@mods", modsJson);
                            insertCmd.Parameters.AddWithValue("@imagePath", p.ImageUrl);
                            insertCmd.Parameters.AddWithValue("@sizesJson", sizesJson);
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    else
                    {
                        using (var updateCmd = new SqliteCommand(@"
                            UPDATE products 
                            SET categoryId = @catId, price = @price, imagePath = @imagePath, sizesJson = @sizesJson, isArchived = 0 
                            WHERE id = @id", connection))
                        {
                            updateCmd.Parameters.AddWithValue("@id", existingProdId);
                            updateCmd.Parameters.AddWithValue("@catId", categoryId);
                            updateCmd.Parameters.AddWithValue("@price", p.BasePrice);
                            updateCmd.Parameters.AddWithValue("@imagePath", p.ImageUrl);
                            updateCmd.Parameters.AddWithValue("@sizesJson", sizesJson);
                            updateCmd.ExecuteNonQuery();
                        }
                    }
                }
            }

            try
            {
                if (existingConnection != null)
                {
                    ExecuteSeeding(existingConnection);
                }
                else
                {
                    using (var conn = new SqliteConnection(ConnectionString))
                    {
                        conn.Open();
                        ExecuteSeeding(conn);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error seeding fridge drinks: {ex.Message}");
            }
        }
        #endregion

        #region Products
        public static List<Product> GetProducts(bool includeArchived = false)
        {
            var list = new List<Product>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql;
                if (!includeArchived)
                {
                    sql = @"
                        SELECT p.id, p.nameAr, p.categoryId, p.price, p.unit, p.modifiersJson, p.isArchived, p.recipeJson, p.imagePath, p.sizesJson 
                        FROM products p
                        LEFT JOIN categories c ON p.categoryId = c.id
                        WHERE p.isArchived = 0 AND (c.isArchived IS NULL OR c.isArchived = 0)
                        ORDER BY CASE WHEN c.nameAr LIKE '%ثلاج%' THEN 0 ELSE 1 END, p.id ASC";
                }
                else
                {
                    sql = @"
                        SELECT p.id, p.nameAr, p.categoryId, p.price, p.unit, p.modifiersJson, p.isArchived, p.recipeJson, p.imagePath, p.sizesJson 
                        FROM products p
                        LEFT JOIN categories c ON p.categoryId = c.id
                        ORDER BY CASE WHEN c.nameAr LIKE '%ثلاج%' THEN 0 ELSE 1 END, p.id ASC";
                }
                using (var cmd = new SqliteCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Product
                        {
                            Id = reader.GetInt32(0),
                            NameAr = reader.GetString(1),
                            CategoryId = reader.GetInt32(2),
                            Price = reader.GetDouble(3),
                            Unit = reader.GetString(4),
                            ModifiersJson = reader.GetString(5),
                            IsArchived = reader.GetInt32(6) == 1,
                            RecipeJson = reader.GetString(7),
                            ImagePath = reader.IsDBNull(8) ? null : reader.GetString(8),
                            SizesJson = reader.IsDBNull(9) ? "[]" : reader.GetString(9)
                        });
                    }
                }
            }
            return list;
        }

        public static void SaveProduct(Product prod)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long prodId = prod.Id;
                        string sql = prod.Id == 0 
                            ? "INSERT INTO products (nameAr, categoryId, price, unit, modifiersJson, isArchived, recipeJson, imagePath, sizesJson) VALUES (@name, @cat, @price, @unit, @mods, @archived, @recipe, @imagePath, @sizesJson); SELECT last_insert_rowid();" 
                            : "UPDATE products SET nameAr = @name, categoryId = @cat, price = @price, unit = @unit, modifiersJson = @mods, isArchived = @archived, recipeJson = @recipe, imagePath = @imagePath, sizesJson = @sizesJson WHERE id = @id";
                        using (var cmd = new SqliteCommand(sql, connection, transaction))
                        {
                            if (prod.Id != 0)
                            {
                                cmd.Parameters.AddWithValue("@id", prod.Id);
                            }
                            cmd.Parameters.AddWithValue("@name", prod.NameAr);
                            cmd.Parameters.AddWithValue("@cat", prod.CategoryId);
                            cmd.Parameters.AddWithValue("@price", prod.Price);
                            cmd.Parameters.AddWithValue("@unit", prod.Unit);
                            cmd.Parameters.AddWithValue("@mods", prod.ModifiersJson);
                            cmd.Parameters.AddWithValue("@archived", prod.IsArchived ? 1 : 0);
                            cmd.Parameters.AddWithValue("@recipe", prod.RecipeJson);
                            cmd.Parameters.AddWithValue("@imagePath", (object?)prod.ImagePath ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@sizesJson", prod.SizesJson ?? "[]");
                            
                            if (prod.Id == 0)
                            {
                                prodId = (long)(cmd.ExecuteScalar() ?? 0L);
                                prod.Id = (int)prodId;
                            }
                            else
                            {
                                cmd.ExecuteNonQuery();
                            }
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
        #endregion

        #region Inventory
        public static List<InventoryItem> GetInventory()
        {
            var list = new List<InventoryItem>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, nameAr, stockLevel, unit, minStockLevel FROM inventory", connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new InventoryItem
                        {
                            Id = reader.GetInt32(0),
                            NameAr = reader.GetString(1),
                            StockLevel = reader.GetDouble(2),
                            Unit = reader.GetString(3),
                            MinStockLevel = reader.GetDouble(4)
                        });
                    }
                }
            }
            return list;
        }

        public static void SaveInventoryItem(InventoryItem item)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = item.Id == 0 
                    ? "INSERT INTO inventory (nameAr, stockLevel, unit, minStockLevel) VALUES (@name, @stock, @unit, @minStock)" 
                    : "UPDATE inventory SET nameAr = @name, stockLevel = @stock, unit = @unit, minStockLevel = @minStock WHERE id = @id";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    if (item.Id != 0)
                    {
                        cmd.Parameters.AddWithValue("@id", item.Id);
                    }
                    cmd.Parameters.AddWithValue("@name", item.NameAr);
                    cmd.Parameters.AddWithValue("@stock", item.StockLevel);
                    cmd.Parameters.AddWithValue("@unit", item.Unit);
                    cmd.Parameters.AddWithValue("@minStock", item.MinStockLevel);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public static void AddInventoryStock(int ingredientId, double quantity)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel + @qty WHERE id = @id", connection))
                {
                    cmd.Parameters.AddWithValue("@qty", quantity);
                    cmd.Parameters.AddWithValue("@id", ingredientId);
                    cmd.ExecuteNonQuery();
                }
            }
        }
        #endregion

        #region Tables
        public static List<Table> GetTables()
        {
            var list = new List<Table>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, number, status, currentOrderId FROM tables ORDER BY number", connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Table
                        {
                            Id = reader.GetInt32(0),
                            Number = reader.GetInt32(1),
                            Status = reader.GetString(2),
                            CurrentOrderId = reader.IsDBNull(3) ? null : 
                                             (reader.GetInt64(3) > int.MaxValue || reader.GetInt64(3) <= 0) ? null : 
                                             (int?)reader.GetInt32(3)
                        });
                    }
                }
            }
            return list;
        }

        public static bool TableExists(int number)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT COUNT(1) FROM tables WHERE number = @number", connection))
                {
                    cmd.Parameters.AddWithValue("@number", number);
                    return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                }
            }
        }

        public static void AddTable(int number)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long tableId = 0;
                        using (var cmd = new SqliteCommand("INSERT INTO tables (number, status) VALUES (@number, 'Free'); SELECT last_insert_rowid();", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@number", number);
                            tableId = (long)(cmd.ExecuteScalar() ?? 0L);
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void DeleteTable(int id)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        using (var cmd = new SqliteCommand("DELETE FROM tables WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", id);
                            cmd.ExecuteNonQuery();
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }


        public static Order OpenTable(int tableId, int cashierId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // Check if table is already occupied
                        using (var checkCmd = new SqliteCommand("SELECT status, currentOrderId FROM tables WHERE id = @tableId", connection, transaction))
                        {
                            checkCmd.Parameters.AddWithValue("@tableId", tableId);
                            using (var reader = checkCmd.ExecuteReader())
                            {
                                if (reader.Read())
                                {
                                    string status = reader.GetString(0);
                                    if (status == "Occupied" && !reader.IsDBNull(1))
                                    {
                                        int existingOrderId = reader.GetInt32(1);
                                        transaction.Commit();
                                        return GetOrder(existingOrderId) ?? new Order { Id = existingOrderId, TableId = tableId, CashierId = cashierId, Status = "Active" };
                                    }
                                }
                            }
                        }

                        // 1. Create active order
                        long orderId = 0;
                        string createdAtStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO orders (tableId, cashierId, itemsJson, total, paymentMethod, status, createdAt) 
                            VALUES (@tableId, @cashierId, '[]', 0, 'Cash', 'Active', @createdAt);
                            SELECT last_insert_rowid();", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@tableId", tableId);
                            cmd.Parameters.AddWithValue("@cashierId", cashierId);
                            cmd.Parameters.AddWithValue("@createdAt", createdAtStr);
                            orderId = (long)(cmd.ExecuteScalar() ?? 0L);
                        }

                        // 2. Set table status to Occupied
                        using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Occupied', currentOrderId = @orderId WHERE id = @tableId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@orderId", orderId);
                            cmd.Parameters.AddWithValue("@tableId", tableId);
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();

                        return new Order
                        {
                            Id = (int)orderId,
                            TableId = tableId,
                            CashierId = cashierId,
                            ItemsJson = "[]",
                            Total = 0,
                            Discount = 0,
                            PaymentMethod = "Cash",
                            Status = "Active",
                            CreatedAt = ParseDateTimeSafely(createdAtStr)
                        };
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void UpdateActiveOrderItems(int orderId, List<OrderItem> items, double total, double discount, string? notes = null)
        {
            string itemsJson = JsonSerializer.Serialize(items);
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        using (var cmd = new SqliteCommand("UPDATE orders SET itemsJson = @items, total = @total, discount = @discount, notes = @notes WHERE id = @orderId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@items", itemsJson);
                            cmd.Parameters.AddWithValue("@total", total);
                            cmd.Parameters.AddWithValue("@discount", discount);
                            cmd.Parameters.AddWithValue("@notes", (object?)notes ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@orderId", orderId);
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static Order? GetOrder(int orderId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, tableId, cashierId, itemsJson, total, paymentMethod, status, createdAt, completedAt, discount, notes FROM orders WHERE id = @id", connection))
                {
                    cmd.Parameters.AddWithValue("@id", orderId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new Order
                            {
                                Id = reader.GetInt32(0),
                                TableId = reader.GetInt32(1),
                                CashierId = reader.GetInt32(2),
                                ItemsJson = reader.GetString(3),
                                Total = reader.GetDouble(4),
                                PaymentMethod = reader.GetString(5),
                                Status = reader.GetString(6),
                                CreatedAt = ParseDateTimeSafely(reader.GetString(7)),
                                CompletedAt = reader.IsDBNull(8) ? (DateTime?)null : ParseDateTimeSafely(reader.GetString(8)),
                                Discount = reader.IsDBNull(9) ? 0.0 : reader.GetDouble(9),
                                Notes = reader.IsDBNull(10) ? string.Empty : reader.GetString(10)
                            };
                        }
                    }
                }
            }
            return null;
        }

        public static void CloseTableAndPay(int tableId, int orderId, string paymentMethod, int cashierId, int? debtorId = null, string? debtNotes = null)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 1. Get Order items to deduct stock
                        Order? order = null;
                        using (var cmd = new SqliteCommand("SELECT itemsJson FROM orders WHERE id = @orderId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@orderId", orderId);
                            var json = cmd.ExecuteScalar() as string;
                            if (json != null)
                            {
                                order = new Order { ItemsJson = json };
                            }
                        }

                        if (order != null)
                        {
                            var items = JsonSerializer.Deserialize<List<OrderItem>>(order.ItemsJson) ?? new List<OrderItem>();
                            
                            // Deduct Stock
                            foreach (var item in items)
                            {
                                if (item.ProductId <= 0) continue; // Skip virtual/custom products

                                // Get product recipe
                                string recipeJson = "";
                                using (var cmd = new SqliteCommand("SELECT recipeJson FROM products WHERE id = @prodId", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@prodId", item.ProductId);
                                    recipeJson = (cmd.ExecuteScalar() as string) ?? "{}";
                                }

                                var recipe = JsonSerializer.Deserialize<Dictionary<string, double>>(recipeJson);
                                if (recipe != null)
                                {
                                    foreach (var kvp in recipe)
                                    {
                                        if (int.TryParse(kvp.Key, out int ingredientId))
                                        {
                                            double totalDeduction = kvp.Value * item.Quantity;
                                            using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel - @deduction WHERE id = @id", connection, transaction))
                                            {
                                                cmd.Parameters.AddWithValue("@deduction", totalDeduction);
                                                cmd.Parameters.AddWithValue("@id", ingredientId);
                                                cmd.ExecuteNonQuery();
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        // 2. Mark order completed and update cashier
                        string completedAtStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        using (var cmd = new SqliteCommand(@"
                            UPDATE orders 
                            SET status = 'Completed', paymentMethod = @payment, completedAt = @completedAt, cashierId = @cashierId
                            WHERE id = @orderId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@payment", paymentMethod);
                            cmd.Parameters.AddWithValue("@completedAt", completedAtStr);
                            cmd.Parameters.AddWithValue("@cashierId", cashierId);
                            cmd.Parameters.AddWithValue("@orderId", orderId);
                            cmd.ExecuteNonQuery();
                        }

                        // If payment is Debt and debtorId is specified, insert into debts table
                        if (paymentMethod == "Debt" && debtorId.HasValue)
                        {
                            double orderTotal = 0;
                            using (var cmd = new SqliteCommand("SELECT total FROM orders WHERE id = @orderId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@orderId", orderId);
                                orderTotal = Convert.ToDouble(cmd.ExecuteScalar() ?? 0.0);
                            }

                            using (var cmd = new SqliteCommand(@"
                                INSERT INTO debts (debtorId, orderId, amount, remainingAmount, notes, createdAt, status)
                                VALUES (@debtorId, @orderId, @amount, @amount, @notes, @createdAt, 'Pending')", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@debtorId", debtorId.Value);
                                cmd.Parameters.AddWithValue("@orderId", orderId);
                                cmd.Parameters.AddWithValue("@amount", orderTotal);
                                cmd.Parameters.AddWithValue("@notes", (object?)debtNotes ?? DBNull.Value);
                                cmd.Parameters.AddWithValue("@createdAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
                                cmd.ExecuteNonQuery();
                            }
                        }

                        // 3. Reset table status to Free
                        using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Free', currentOrderId = NULL WHERE id = @tableId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@tableId", tableId);
                            cmd.ExecuteNonQuery();
                        }


                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void CancelActiveOrderAndFreeTable(int tableId, int? orderId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        if (orderId.HasValue)
                        {
                            // 1. Mark order as Cancelled
                            string completedAtStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                            using (var cmd = new SqliteCommand(@"
                                UPDATE orders 
                                SET status = 'Cancelled', completedAt = @completedAt 
                                WHERE id = @orderId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@completedAt", completedAtStr);
                                cmd.Parameters.AddWithValue("@orderId", orderId.Value);
                                cmd.ExecuteNonQuery();
                            }

                        }

                        // 2. Reset table status to Free
                        using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Free', currentOrderId = NULL WHERE id = @tableId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@tableId", tableId);
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
        #endregion

        #region Shifts
        public static Shift? GetActiveShift()
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("SELECT id, cashierId, startTime, startingCash, status FROM shifts WHERE status = 'Open' ORDER BY id DESC LIMIT 1", connection))
                using (var reader = cmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        return new Shift
                        {
                            Id = reader.GetInt32(0),
                            CashierId = reader.GetInt32(1),
                            StartTime = ParseDateTimeSafely(reader.GetString(2)),
                            StartingCash = reader.GetDouble(3),
                            Status = reader.GetString(4)
                        };
                    }
                }
            }
            return null;
        }

        public static void OpenShift(int cashierId, double startingCash)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        string nowStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

                        // Ensure any previous unclosed orphan open shifts are cleanly closed
                        using (var closeOldCmd = new SqliteCommand("UPDATE shifts SET status = 'Closed', endTime = @now WHERE status = 'Open'", connection, transaction))
                        {
                            closeOldCmd.Parameters.AddWithValue("@now", nowStr);
                            closeOldCmd.ExecuteNonQuery();
                        }

                        long shiftId = 0;
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO shifts (cashierId, startTime, startingCash, status) 
                            VALUES (@cashierId, @start, @cash, 'Open');
                            SELECT last_insert_rowid();", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@cashierId", cashierId);
                            cmd.Parameters.AddWithValue("@start", nowStr);
                            cmd.Parameters.AddWithValue("@cash", startingCash);
                            shiftId = (long)(cmd.ExecuteScalar() ?? 0L);
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void CloseShift(int shiftId, double endingCash, double expectedCash, double shortageOverage)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        string endTimeStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        using (var cmd = new SqliteCommand(@"
                            UPDATE shifts 
                            SET status = 'Closed', endTime = @end, endingCash = @cash, expectedCash = @expectedCash, shortageOverage = @shortageOverage 
                            WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@end", endTimeStr);
                            cmd.Parameters.AddWithValue("@cash", endingCash);
                            cmd.Parameters.AddWithValue("@expectedCash", expectedCash);
                            cmd.Parameters.AddWithValue("@shortageOverage", shortageOverage);
                            cmd.Parameters.AddWithValue("@id", shiftId);
                            cmd.ExecuteNonQuery();
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void DeleteShift(int shiftId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();

                // Check if shift is open
                using (var checkCmd = new SqliteCommand("SELECT status FROM shifts WHERE id = @id", connection))
                {
                    checkCmd.Parameters.AddWithValue("@id", shiftId);
                    var status = checkCmd.ExecuteScalar() as string;
                    if (status == "Open")
                    {
                        throw new InvalidOperationException("لا يمكن حذف وردية مفتوحة حالياً. يرجى إغلاقها أولاً.");
                    }
                }

                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 1. Delete associated expenses
                        using (var cmd = new SqliteCommand("DELETE FROM expenses WHERE shiftId = @shiftId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@shiftId", shiftId);
                            cmd.ExecuteNonQuery();
                        }

                        // 2. Delete the shift
                        using (var cmd = new SqliteCommand("DELETE FROM shifts WHERE id = @shiftId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@shiftId", shiftId);
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void WipeTransactionalData()
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 1. Wipe transactional tables
                        using (var cmd = new SqliteCommand("DELETE FROM debt_payments;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM debts;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM debtors;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM expenses;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM orders;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM shifts;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand("DELETE FROM audit_logs;", connection, transaction)) { cmd.ExecuteNonQuery(); }


                        // 2. Re-seed/Reset Inventory
                        using (var cmd = new SqliteCommand("DELETE FROM inventory;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO inventory (nameAr, stockLevel, unit, minStockLevel) VALUES 
                            ('حبوب القهوة', 5000, 'Grams', 500),
                            ('حليب كامل الدسم', 10000, 'ml', 1000),
                            ('معسل تفاحتين', 1000, 'Grams', 200),
                            ('برتقال', 100, 'Pieces', 10),
                            ('ليمون ونعنع معسل', 1000, 'Grams', 200);", connection, transaction))
                        {
                            cmd.ExecuteNonQuery();
                        }

                        // 3. Re-seed/Reset 21 Tables
                        using (var cmd = new SqliteCommand("DELETE FROM tables;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO tables (number, status) VALUES 
                            (1, 'Free'), (2, 'Free'), (3, 'Free'), (4, 'Free'), 
                            (5, 'Free'), (6, 'Free'), (7, 'Free'), (8, 'Free'), 
                            (9, 'Free'), (10, 'Free'), (11, 'Free'), (12, 'Free'),
                            (13, 'Free'), (14, 'Free'), (15, 'Free'), (16, 'Free'),
                            (17, 'Free'), (18, 'Free'), (19, 'Free'), (20, 'Free'), (21, 'Free');", connection, transaction))
                        {
                            cmd.ExecuteNonQuery();
                        }

                        // 4. Re-seed/Reset Users (Admin only - Waiters must be created by Admin)
                        using (var cmd = new SqliteCommand("DELETE FROM users;", connection, transaction)) { cmd.ExecuteNonQuery(); }
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO users (username, pin, role) VALUES 
                            ('حسين (مدير)', '1234', 'Admin');", connection, transaction))
                        {
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch (Exception)
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
        #endregion

        #region Reports
        public static List<Order> GetCompletedOrders(DateTime fromDate, DateTime toDate)
        {
            var list = new List<Order>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                // We'll read completed orders in range
                string sql = "SELECT id, tableId, cashierId, itemsJson, total, paymentMethod, status, createdAt, completedAt, discount FROM orders WHERE status = 'Completed' AND completedAt BETWEEN @from AND @to";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    cmd.Parameters.AddWithValue("@from", fromDate.Date.ToString("yyyy-MM-dd 00:00:00"));
                    cmd.Parameters.AddWithValue("@to", toDate.Date.ToString("yyyy-MM-dd 23:59:59"));

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new Order
                            {
                                Id = (int)reader.GetInt64(0),
                                TableId = reader.GetInt32(1),
                                CashierId = reader.GetInt32(2),
                                ItemsJson = reader.GetString(3),
                                Total = reader.GetDouble(4),
                                PaymentMethod = reader.GetString(5),
                                Status = reader.GetString(6),
                                CreatedAt = ParseDateTimeSafely(reader.GetString(7)),
                                CompletedAt = reader.IsDBNull(8) ? (DateTime?)null : ParseDateTimeSafely(reader.GetString(8)),
                                Discount = reader.IsDBNull(9) ? 0.0 : reader.GetDouble(9)
                            });
                        }
                    }
                }
            }
            return list;
        }

        public static List<Order> GetRecentCompletedOrders(int limit = 50)
        {
            var list = new List<Order>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = @"
                    SELECT id, tableId, cashierId, itemsJson, total, paymentMethod, status, createdAt, completedAt, discount 
                    FROM orders 
                    WHERE status = 'Completed' 
                    ORDER BY completedAt DESC 
                    LIMIT @limit";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    cmd.Parameters.AddWithValue("@limit", limit);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new Order
                            {
                                Id = (int)reader.GetInt64(0),
                                TableId = reader.GetInt32(1),
                                CashierId = reader.GetInt32(2),
                                ItemsJson = reader.GetString(3),
                                Total = reader.GetDouble(4),
                                PaymentMethod = reader.GetString(5),
                                Status = reader.GetString(6),
                                CreatedAt = ParseDateTimeSafely(reader.GetString(7)),
                                CompletedAt = reader.IsDBNull(8) ? (DateTime?)null : ParseDateTimeSafely(reader.GetString(8)),
                                Discount = reader.IsDBNull(9) ? 0.0 : reader.GetDouble(9)
                            });
                        }
                    }
                }
            }
            return list;
        }

        public static List<ShiftReportRow> GetShiftReports(DateTime fromDate, DateTime toDate)
        {
            var list = new List<ShiftReportRow>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = @"
                    SELECT 
                        s.id, 
                        s.cashierId, 
                        COALESCE(u.username, 'موظف محذوف (#' || s.cashierId || ')') AS username, 
                        s.startTime, 
                        s.endTime, 
                        s.startingCash, 
                        s.endingCash, 
                        s.status,
                        COALESCE(s.expectedCash, 0.0),
                        COALESCE(s.shortageOverage, 0.0),
                        COALESCE((
                            SELECT SUM(o.total) 
                            FROM orders o 
                            WHERE o.status = 'Completed' 
                              AND o.completedAt >= s.startTime 
                              AND (s.endTime IS NULL OR o.completedAt <= s.endTime)
                        ), 0.0) AS shiftSales,
                        COALESCE((
                            SELECT SUM(o.total) 
                            FROM orders o 
                            WHERE o.status = 'Completed' 
                              AND o.completedAt >= s.startTime 
                              AND (s.endTime IS NULL OR o.completedAt <= s.endTime)
                              AND o.paymentMethod = 'Cash'
                        ), 0.0) AS cashSales,
                        COALESCE((
                            SELECT SUM(o.total) 
                            FROM orders o 
                            WHERE o.status = 'Completed' 
                              AND o.completedAt >= s.startTime 
                              AND (s.endTime IS NULL OR o.completedAt <= s.endTime)
                              AND o.paymentMethod = 'Card'
                        ), 0.0) AS cardSales,
                        COALESCE((
                            SELECT SUM(o.total) 
                            FROM orders o 
                            WHERE o.status = 'Completed' 
                              AND o.completedAt >= s.startTime 
                              AND (s.endTime IS NULL OR o.completedAt <= s.endTime)
                              AND o.paymentMethod = 'Debt'
                        ), 0.0) AS debtSales,
                        COALESCE((
                            SELECT SUM(dp.amountPaid)
                            FROM debt_payments dp
                            WHERE dp.shiftId = s.id
                              AND dp.paymentMethod = 'Cash'
                        ), 0.0) AS debtCashPayments,
                        COALESCE((
                            SELECT SUM(dp.amountPaid)
                            FROM debt_payments dp
                            WHERE dp.shiftId = s.id
                              AND dp.paymentMethod = 'Card'
                        ), 0.0) AS debtCardPayments,
                        COALESCE((
                            SELECT SUM(e.amount)
                            FROM expenses e
                            WHERE e.shiftId = s.id
                        ), 0.0) AS totalExpenses
                    FROM shifts s
                    LEFT JOIN users u ON s.cashierId = u.id
                    WHERE s.startTime BETWEEN @from AND @to
                    ORDER BY s.startTime DESC";

                using (var cmd = new SqliteCommand(sql, connection))
                {
                    cmd.Parameters.AddWithValue("@from", fromDate.Date.ToString("yyyy-MM-dd 00:00:00"));
                    cmd.Parameters.AddWithValue("@to", toDate.Date.ToString("yyyy-MM-dd 23:59:59"));

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new ShiftReportRow
                            {
                                Id = reader.GetInt32(0),
                                CashierId = reader.GetInt32(1),
                                CashierName = reader.GetString(2),
                                StartTime = ParseDateTimeSafely(reader.GetString(3)),
                                EndTime = reader.IsDBNull(4) ? (DateTime?)null : ParseDateTimeSafely(reader.GetString(4)),
                                StartingCash = reader.GetDouble(5),
                                EndingCash = reader.IsDBNull(6) ? (double?)null : reader.GetDouble(6),
                                Status = reader.GetString(7),
                                StoredExpectedCash = reader.GetDouble(8),
                                StoredShortageOverage = reader.GetDouble(9),
                                ShiftSales = reader.GetDouble(10),
                                CashSales = reader.GetDouble(11),
                                CardSales = reader.GetDouble(12),
                                DebtSales = reader.GetDouble(13),
                                DebtCashPayments = reader.GetDouble(14),
                                DebtCardPayments = reader.GetDouble(15),
                                TotalExpenses = reader.GetDouble(16)
                            });
                        }
                    }
                }
            }
            return list;
        }

        #region Expenses (Petty Cash)
        public static void AddExpense(int shiftId, double amount, string description, int? inventoryItemId = null, double quantity = 0)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();

                // If shiftId is not valid, assign to latest shift or active shift
                if (shiftId <= 0)
                {
                    using (var findCmd = new SqliteCommand("SELECT id FROM shifts ORDER BY id DESC LIMIT 1", connection))
                    {
                        var res = findCmd.ExecuteScalar();
                        if (res != null && res != DBNull.Value)
                        {
                            shiftId = Convert.ToInt32(res);
                        }
                        else
                        {
                            shiftId = 1;
                        }
                    }
                }

                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long expenseId = 0;
                        string createdAtStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO expenses (shiftId, amount, description, createdAt, inventoryItemId, quantity) 
                            VALUES (@shiftId, @amount, @description, @createdAt, @inventoryItemId, @quantity);
                            SELECT last_insert_rowid();", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@shiftId", shiftId);
                            cmd.Parameters.AddWithValue("@amount", amount);
                            cmd.Parameters.AddWithValue("@description", description);
                            cmd.Parameters.AddWithValue("@createdAt", createdAtStr);
                            cmd.Parameters.AddWithValue("@inventoryItemId", (object?)inventoryItemId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@quantity", quantity);
                            expenseId = (long)(cmd.ExecuteScalar() ?? 0L);
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static List<Expense> GetAllExpenses(DateTime? fromDate = null, DateTime? toDate = null, int? shiftId = null, int? cashierId = null)
        {
            var list = new List<Expense>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                var query = @"
                    SELECT 
                        e.id, 
                        e.shiftId, 
                        e.amount, 
                        e.description, 
                        e.createdAt, 
                        e.inventoryItemId, 
                        e.quantity,
                        COALESCE(s.cashierId, 0) AS cashierId,
                        COALESCE(u.username, 'غير معروف') AS cashierName,
                        COALESCE(inv.nameAr, '') AS inventoryName,
                        COALESCE(inv.unit, '') AS inventoryUnit
                    FROM expenses e
                    LEFT JOIN shifts s ON e.shiftId = s.id
                    LEFT JOIN users u ON s.cashierId = u.id
                    LEFT JOIN inventory inv ON e.inventoryItemId = inv.id
                    WHERE 1=1";

                if (fromDate.HasValue)
                {
                    query += " AND e.createdAt >= @fromDate";
                }
                if (toDate.HasValue)
                {
                    query += " AND e.createdAt <= @toDate";
                }
                if (shiftId.HasValue && shiftId.Value > 0)
                {
                    query += " AND e.shiftId = @shiftId";
                }
                if (cashierId.HasValue && cashierId.Value > 0)
                {
                    query += " AND s.cashierId = @cashierId";
                }

                query += " ORDER BY e.createdAt DESC";

                using (var cmd = new SqliteCommand(query, connection))
                {
                    if (fromDate.HasValue)
                    {
                        cmd.Parameters.AddWithValue("@fromDate", fromDate.Value.ToString("yyyy-MM-dd 00:00:00", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    if (toDate.HasValue)
                    {
                        cmd.Parameters.AddWithValue("@toDate", toDate.Value.ToString("yyyy-MM-dd 23:59:59", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    if (shiftId.HasValue && shiftId.Value > 0)
                    {
                        cmd.Parameters.AddWithValue("@shiftId", shiftId.Value);
                    }
                    if (cashierId.HasValue && cashierId.Value > 0)
                    {
                        cmd.Parameters.AddWithValue("@cashierId", cashierId.Value);
                    }

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new Expense
                            {
                                Id = reader.GetInt32(0),
                                ShiftId = reader.GetInt32(1),
                                Amount = reader.GetDouble(2),
                                Description = reader.GetString(3),
                                CreatedAt = ParseDateTimeSafely(reader.GetString(4)),
                                InventoryItemId = reader.IsDBNull(5) ? (int?)null : reader.GetInt32(5),
                                Quantity = reader.IsDBNull(6) ? 0.0 : reader.GetDouble(6),
                                CashierId = reader.GetInt32(7),
                                CashierName = reader.GetString(8),
                                InventoryItemName = reader.GetString(9),
                                InventoryUnit = reader.GetString(10)
                            });
                        }
                    }
                }
            }
            return list;
        }

        public static List<Expense> GetExpensesByShift(int shiftId)
        {
            return GetAllExpenses(shiftId: shiftId);
        }

        public static void DeleteExpense(int expenseId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 1. Get the expense details to see if we need to revert inventory stock
                        int? inventoryItemId = null;
                        double quantity = 0;
                        using (var cmd = new SqliteCommand("SELECT inventoryItemId, quantity FROM expenses WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", expenseId);
                            using (var reader = cmd.ExecuteReader())
                            {
                                if (reader.Read())
                                {
                                    inventoryItemId = reader.IsDBNull(0) ? (int?)null : reader.GetInt32(0);
                                    quantity = reader.IsDBNull(1) ? 0.0 : reader.GetDouble(1);
                                }
                            }
                        }

                        // 2. Revert inventory stock if needed
                        if (inventoryItemId.HasValue && inventoryItemId.Value > 0 && quantity > 0)
                        {
                            using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel - @qty WHERE id = @id", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@qty", quantity);
                                cmd.Parameters.AddWithValue("@id", inventoryItemId.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }

                        // 3. Delete the expense
                        using (var cmd = new SqliteCommand("DELETE FROM expenses WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", expenseId);
                            cmd.ExecuteNonQuery();
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void UpdateExpense(int expenseId, double amount, string description, int? inventoryItemId = null, double quantity = 0)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 1. Retrieve current/old expense values to revert old inventory stock
                        int? oldInventoryItemId = null;
                        double oldQuantity = 0;
                        string createdAt = "";
                        int shiftId = 0;
                        using (var cmd = new SqliteCommand("SELECT inventoryItemId, quantity, createdAt, shiftId FROM expenses WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", expenseId);
                            using (var reader = cmd.ExecuteReader())
                            {
                                if (reader.Read())
                                {
                                    oldInventoryItemId = reader.IsDBNull(0) ? (int?)null : reader.GetInt32(0);
                                    oldQuantity = reader.IsDBNull(1) ? 0.0 : reader.GetDouble(1);
                                    createdAt = reader.GetString(2);
                                    shiftId = reader.GetInt32(3);
                                }
                            }
                        }

                        // 2. Revert old inventory stock if it existed
                        if (oldInventoryItemId.HasValue && oldInventoryItemId.Value > 0 && oldQuantity > 0)
                        {
                            // Deduct the old quantity from inventory
                            using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel - @deduction WHERE id = @id", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@deduction", oldQuantity);
                                cmd.Parameters.AddWithValue("@id", oldInventoryItemId.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }

                        // 3. Update the expense record in DB
                        using (var cmd = new SqliteCommand(@"
                            UPDATE expenses 
                            SET amount = @amount, description = @description, inventoryItemId = @inventoryItemId, quantity = @quantity 
                            WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@amount", amount);
                            cmd.Parameters.AddWithValue("@description", description);
                            cmd.Parameters.AddWithValue("@inventoryItemId", (object?)inventoryItemId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@quantity", quantity);
                            cmd.Parameters.AddWithValue("@id", expenseId);
                            cmd.ExecuteNonQuery();
                        }

                        // 4. Apply new inventory stock if it is linked
                        if (inventoryItemId.HasValue && inventoryItemId.Value > 0 && quantity > 0)
                        {
                            using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel + @addition WHERE id = @id", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@addition", quantity);
                                cmd.Parameters.AddWithValue("@id", inventoryItemId.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void GetShiftStats(int shiftId, out double cashSales, out double cardSales, out double totalExpenses, out double debtCashPayments, out double debtCardPayments)
        {
            cashSales = 0;
            cardSales = 0;
            totalExpenses = 0;
            debtCashPayments = 0;
            debtCardPayments = 0;

            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();

                // 1. Get shift start/end times
                string startTime = "";
                string? endTime = null;
                using (var cmd = new SqliteCommand("SELECT startTime, endTime FROM shifts WHERE id = @shiftId", connection))
                {
                    cmd.Parameters.AddWithValue("@shiftId", shiftId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            startTime = reader.GetString(0);
                            endTime = reader.IsDBNull(1) ? null : reader.GetString(1);
                        }
                    }
                }

                // 2. Query cash/card sales in this time range
                string salesSql = @"
                    SELECT 
                        COALESCE(SUM(CASE WHEN paymentMethod = 'Cash' THEN total ELSE 0 END), 0.0) AS cashSales,
                        COALESCE(SUM(CASE WHEN paymentMethod = 'Card' THEN total ELSE 0 END), 0.0) AS cardSales
                    FROM orders
                    WHERE status = 'Completed'
                      AND completedAt >= @startTime
                      AND (@endTime IS NULL OR completedAt <= @endTime)";
                using (var cmd = new SqliteCommand(salesSql, connection))
                {
                    cmd.Parameters.AddWithValue("@startTime", startTime);
                    cmd.Parameters.AddWithValue("@endTime", (object?)endTime ?? DBNull.Value);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            cashSales = reader.GetDouble(0);
                            cardSales = reader.GetDouble(1);
                        }
                    }
                }

                // 3. Query total expenses for this shift
                using (var cmd = new SqliteCommand("SELECT COALESCE(SUM(amount), 0.0) FROM expenses WHERE shiftId = @shiftId", connection))
                {
                    cmd.Parameters.AddWithValue("@shiftId", shiftId);
                    totalExpenses = Convert.ToDouble(cmd.ExecuteScalar() ?? 0.0);
                }

                // 4. Query debt payments (repayments) made during this shift
                string debtPaymentsSql = @"
                    SELECT 
                        COALESCE(SUM(CASE WHEN paymentMethod = 'Cash' THEN amountPaid ELSE 0 END), 0.0) AS debtCash,
                        COALESCE(SUM(CASE WHEN paymentMethod = 'Card' THEN amountPaid ELSE 0 END), 0.0) AS debtCard
                    FROM debt_payments
                    WHERE shiftId = @shiftId";
                using (var cmd = new SqliteCommand(debtPaymentsSql, connection))
                {
                    cmd.Parameters.AddWithValue("@shiftId", shiftId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            debtCashPayments = reader.GetDouble(0);
                            debtCardPayments = reader.GetDouble(1);
                        }
                    }
                }
            }
        }

        public static void ProcessPartialPayment(int tableId, int orderId, int cashierId, string paidItemsJson, double paidTotal, string paymentMethod, string remainingItemsJson, double remainingTotal, int? debtorId = null, string? debtNotes = null)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long newOrderId = 0;
                        string nowStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        string insertOrderSql = @"
                            INSERT INTO orders (tableId, cashierId, itemsJson, total, paymentMethod, status, createdAt, completedAt)
                            VALUES (@tableId, @cashierId, @itemsJson, @total, @payment, 'Completed', @created, @completed);
                            SELECT last_insert_rowid();";
                        using (var cmd = new SqliteCommand(insertOrderSql, connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@tableId", tableId);
                            cmd.Parameters.AddWithValue("@cashierId", cashierId);
                            cmd.Parameters.AddWithValue("@itemsJson", paidItemsJson);
                            cmd.Parameters.AddWithValue("@total", paidTotal);
                            cmd.Parameters.AddWithValue("@payment", paymentMethod);
                            cmd.Parameters.AddWithValue("@created", nowStr);
                            cmd.Parameters.AddWithValue("@completed", nowStr);
                            newOrderId = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
                        }

                        // If payment is Debt and debtorId is specified, insert into debts table
                        if (paymentMethod == "Debt" && debtorId.HasValue)
                        {
                            using (var cmd = new SqliteCommand(@"
                                INSERT INTO debts (debtorId, orderId, amount, remainingAmount, notes, createdAt, status)
                                VALUES (@debtorId, @orderId, @amount, @amount, @notes, @createdAt, 'Pending')", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@debtorId", debtorId.Value);
                                cmd.Parameters.AddWithValue("@orderId", newOrderId);
                                cmd.Parameters.AddWithValue("@amount", paidTotal);
                                cmd.Parameters.AddWithValue("@notes", (object?)debtNotes ?? DBNull.Value);
                                cmd.Parameters.AddWithValue("@createdAt", nowStr);
                                cmd.ExecuteNonQuery();
                            }
                        }

                        var paidItems = JsonSerializer.Deserialize<List<OrderItem>>(paidItemsJson) ?? new List<OrderItem>();
                        foreach (var item in paidItems)
                        {
                            if (item.ProductId <= 0) continue; // Skip virtual/custom products

                            string recipeJson = "";
                            using (var cmd = new SqliteCommand("SELECT recipeJson FROM products WHERE id = @prodId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@prodId", item.ProductId);
                                recipeJson = (cmd.ExecuteScalar() as string) ?? "{}";
                            }

                            var recipe = JsonSerializer.Deserialize<Dictionary<string, double>>(recipeJson);
                            if (recipe != null)
                            {
                                foreach (var kvp in recipe)
                                {
                                    if (int.TryParse(kvp.Key, out int ingredientId))
                                    {
                                        double totalDeduction = kvp.Value * item.Quantity;
                                        using (var cmd = new SqliteCommand("UPDATE inventory SET stockLevel = stockLevel - @deduction WHERE id = @id", connection, transaction))
                                        {
                                            cmd.Parameters.AddWithValue("@deduction", totalDeduction);
                                            cmd.Parameters.AddWithValue("@id", ingredientId);
                                            cmd.ExecuteNonQuery();
                                        }
                                    }
                                }
                            }
                        }

                        var remainingItems = JsonSerializer.Deserialize<List<OrderItem>>(remainingItemsJson) ?? new List<OrderItem>();
                        if (remainingItems.Count > 0)
                        {
                            using (var cmd = new SqliteCommand("UPDATE orders SET itemsJson = @itemsJson, total = @total WHERE id = @orderId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@itemsJson", remainingItemsJson);
                                cmd.Parameters.AddWithValue("@total", remainingTotal);
                                cmd.Parameters.AddWithValue("@orderId", orderId);
                                cmd.ExecuteNonQuery();
                            }
                        }
                        else
                        {
                            using (var cmd = new SqliteCommand("UPDATE orders SET status = 'Completed', completedAt = @completed WHERE id = @orderId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@completed", nowStr);
                                cmd.Parameters.AddWithValue("@orderId", orderId);
                                cmd.ExecuteNonQuery();
                            }

                            using (var cmd = new SqliteCommand("UPDATE tables SET status = 'Free', currentOrderId = NULL WHERE id = @tableId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@tableId", tableId);
                                cmd.ExecuteNonQuery();
                            }
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
        #endregion
        #endregion

        #region Backup and Restore
        public static void BackupDatabase(string targetPath)
        {
            // Close connection pool so SQLite doesn't lock the file and backup using the SQLite Backup API
            SqliteConnection.ClearAllPools();
            if (File.Exists(DbPath))
            {
                using (var source = new SqliteConnection(ConnectionString))
                using (var destination = new SqliteConnection($"Data Source={targetPath}"))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }
            }
            else
            {
                throw new FileNotFoundException("لم يتم العثور على قاعدة البيانات الحالية لنسخها.");
            }
        }

        public static void RestoreDatabase(string sourcePath)
        {
            // Close connection pool so SQLite doesn't lock the file
            SqliteConnection.ClearAllPools();

            if (File.Exists(sourcePath))
            {
                using (var source = new SqliteConnection($"Data Source={sourcePath}"))
                using (var destination = new SqliteConnection(ConnectionString))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }
            }
            else
            {
                throw new FileNotFoundException("لم يتم العثور على ملف النسخة الاحتياطية المحدد.");
            }
        }

        public static void BackupFullSystemZip(string targetZipPath)
        {
            // Create a temporary directory to gather files
            string tempDir = Path.Combine(Path.GetTempPath(), "DoubleShoterBackup_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            
            try
            {
                // 1. Backup SQLite database file using SQLite API
                if (File.Exists(DbPath))
                {
                    string dbDest = Path.Combine(tempDir, "double_shoter.db");
                    SqliteConnection.ClearAllPools();
                    using (var source = new SqliteConnection(ConnectionString))
                    using (var destination = new SqliteConnection($"Data Source={dbDest}"))
                    {
                        source.Open();
                        destination.Open();
                        source.BackupDatabase(destination);
                    }
                }
                
                // 1.5. Copy app_settings.json file if it exists
                string settingsSource = DoubleShoter.Helpers.AppPaths.SettingsPath;
                if (File.Exists(settingsSource))
                {
                    string settingsDest = Path.Combine(tempDir, "app_settings.json");
                    File.Copy(settingsSource, settingsDest, true);
                }
                
                // 2. Copy Images folder if it exists
                string imagesSource = DoubleShoter.Helpers.AppPaths.ImagesPath;
                if (Directory.Exists(imagesSource))
                {
                    string imagesDest = Path.Combine(tempDir, "Images");
                    Directory.CreateDirectory(imagesDest);
                    
                    foreach (string file in Directory.GetFiles(imagesSource))
                    {
                        string destFile = Path.Combine(imagesDest, Path.GetFileName(file));
                        File.Copy(file, destFile, true);
                    }
                }
                
                // 3. Compress the temp folder to zip
                if (File.Exists(targetZipPath))
                {
                    File.Delete(targetZipPath);
                }
                ZipFile.CreateFromDirectory(tempDir, targetZipPath);
            }
            finally
            {
                // 4. Delete temp directory
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        public static void RestoreFullSystemZip(string sourceZipPath)
        {
            // Clear connection pools to unlock database file
            SqliteConnection.ClearAllPools();
            
            // Extract zip to a temporary folder
            string tempDir = Path.Combine(Path.GetTempPath(), "DoubleShoterRestore_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            
            try
            {
                ZipFile.ExtractToDirectory(sourceZipPath, tempDir);
                
                // 1. Restore Database file
                string tempDbPath = Path.Combine(tempDir, "double_shoter.db");
                if (File.Exists(tempDbPath))
                {
                    using (var source = new SqliteConnection($"Data Source={tempDbPath}"))
                    using (var destination = new SqliteConnection(ConnectionString))
                    {
                        source.Open();
                        destination.Open();
                        source.BackupDatabase(destination);
                    }
                }
                
                // 1.5. Restore app_settings.json file if it exists
                string tempSettingsPath = Path.Combine(tempDir, "app_settings.json");
                if (File.Exists(tempSettingsPath))
                {
                    string appSettingsPath = DoubleShoter.Helpers.AppPaths.SettingsPath;
                    File.Copy(tempSettingsPath, appSettingsPath, true);
                }
                
                // 2. Restore Images
                string tempImagesPath = Path.Combine(tempDir, "Images");
                if (Directory.Exists(tempImagesPath))
                {
                    string appImagesPath = DoubleShoter.Helpers.AppPaths.ImagesPath;
                    if (!Directory.Exists(appImagesPath))
                    {
                        Directory.CreateDirectory(appImagesPath);
                    }
                    
                    foreach (string file in Directory.GetFiles(tempImagesPath))
                    {
                        string destFile = Path.Combine(appImagesPath, Path.GetFileName(file));
                        File.Copy(file, destFile, true);
                    }
                }
            }
            finally
            {
                // Clean up temp directory
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        public static void BackupFullSystemJson(string targetJsonPath)
        {
            var backupData = new FullSystemBackupData();

            // 1. Backup SQLite database file to a temp location using SQLite Backup API
            if (File.Exists(DbPath))
            {
                string tempDbFile = Path.Combine(Path.GetTempPath(), "temp_db_" + Guid.NewGuid().ToString("N") + ".db");
                SqliteConnection.ClearAllPools();
                using (var source = new SqliteConnection(ConnectionString))
                using (var destination = new SqliteConnection($"Data Source={tempDbFile};Pooling=False"))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }
                SqliteConnection.ClearAllPools();

                try
                {
                    byte[] dbBytes = File.ReadAllBytes(tempDbFile);
                    backupData.DatabaseBase64 = Convert.ToBase64String(dbBytes);
                }
                finally
                {
                    if (File.Exists(tempDbFile))
                    {
                        File.Delete(tempDbFile);
                    }
                }
            }
            else
            {
                throw new FileNotFoundException("لم يتم العثور على قاعدة البيانات الحالية لنسخها.");
            }

            // 2. Read app_settings.json if it exists
            string settingsPath = DoubleShoter.Helpers.AppPaths.SettingsPath;
            if (File.Exists(settingsPath))
            {
                backupData.SettingsJson = File.ReadAllText(settingsPath);
            }

            // 3. Read all images in Images folder
            string imagesPath = DoubleShoter.Helpers.AppPaths.ImagesPath;
            if (Directory.Exists(imagesPath))
            {
                foreach (string file in Directory.GetFiles(imagesPath))
                {
                    try
                    {
                        byte[] imgBytes = File.ReadAllBytes(file);
                        string fileName = Path.GetFileName(file);
                        backupData.Images[fileName] = Convert.ToBase64String(imgBytes);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to backup image {file}: {ex.Message}");
                    }
                }
            }

            // 4. Serialize to target path
            var options = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(backupData, options);
            File.WriteAllText(targetJsonPath, json);
        }

        public static void RestoreFullSystemJson(string sourceJsonPath)
        {
            if (!File.Exists(sourceJsonPath))
            {
                throw new FileNotFoundException("لم يتم العثور على ملف النسخة الاحتياطية المحدد.");
            }

            // 1. Read and deserialize JSON
            string json = File.ReadAllText(sourceJsonPath);
            var backupData = JsonSerializer.Deserialize<FullSystemBackupData>(json);
            if (backupData == null)
            {
                throw new InvalidDataException("ملف النسخة الاحتياطية غير صالح أو فارغ.");
            }

            // Clear connection pools to unlock database file
            SqliteConnection.ClearAllPools();

            // 2. Restore Database
            if (!string.IsNullOrEmpty(backupData.DatabaseBase64))
            {
                byte[] dbBytes = Convert.FromBase64String(backupData.DatabaseBase64);
                string tempDbFile = Path.Combine(Path.GetTempPath(), "temp_restore_" + Guid.NewGuid().ToString("N") + ".db");
                try
                {
                    File.WriteAllBytes(tempDbFile, dbBytes);
                    SqliteConnection.ClearAllPools();
                    using (var source = new SqliteConnection($"Data Source={tempDbFile}"))
                    using (var destination = new SqliteConnection(ConnectionString))
                    {
                        source.Open();
                        destination.Open();
                        source.BackupDatabase(destination);
                    }
                }
                finally
                {
                    if (File.Exists(tempDbFile))
                    {
                        try { File.Delete(tempDbFile); } catch { }
                    }
                }
            }

            // 3. Restore app_settings.json
            if (!string.IsNullOrEmpty(backupData.SettingsJson))
            {
                string settingsPath = DoubleShoter.Helpers.AppPaths.SettingsPath;
                File.WriteAllText(settingsPath, backupData.SettingsJson);
            }

            // 4. Restore Images
            if (backupData.Images != null && backupData.Images.Count > 0)
            {
                string imagesPath = DoubleShoter.Helpers.AppPaths.ImagesPath;
                if (!Directory.Exists(imagesPath))
                {
                    Directory.CreateDirectory(imagesPath);
                }

                foreach (var pair in backupData.Images)
                {
                    try
                    {
                        string fileName = pair.Key;
                        string base64Data = pair.Value;
                        if (!string.IsNullOrEmpty(base64Data))
                        {
                            byte[] imgBytes = Convert.FromBase64String(base64Data);
                            string destFile = Path.Combine(imagesPath, fileName);
                            File.WriteAllBytes(destFile, imgBytes);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to restore image {pair.Key}: {ex.Message}");
                    }
                }
            }
        }
        #endregion

        #region Debts Management
        public static List<Debtor> GetDebtors()
        {
            var list = new List<Debtor>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = @"
                    SELECT d.id, d.name, d.phone, d.createdAt,
                           COALESCE((SELECT SUM(remainingAmount) FROM debts WHERE debtorId = d.id AND status = 'Pending'), 0.0) AS outstanding
                    FROM debtors d
                    ORDER BY d.name";
                using (var cmd = new SqliteCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Debtor
                        {
                            Id = reader.GetInt32(0),
                            Name = reader.GetString(1),
                            Phone = reader.IsDBNull(2) ? null : reader.GetString(2),
                            CreatedAt = reader.GetString(3),
                            TotalOutstanding = reader.GetDouble(4)
                        });
                    }
                }
            }
            return list;
        }

        public static int AddDebtor(string name, string? phone)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var cmd = new SqliteCommand("INSERT INTO debtors (name, phone, createdAt) VALUES (@name, @phone, @createdAt); SELECT last_insert_rowid();", connection))
                {
                    cmd.Parameters.AddWithValue("@name", name);
                    cmd.Parameters.AddWithValue("@phone", (object?)phone ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@createdAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        public static void DeleteDebtor(int debtorId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // Check if debtor has outstanding debt
                        double outstanding = 0;
                        using (var cmd = new SqliteCommand("SELECT SUM(remainingAmount) FROM debts WHERE debtorId = @debtorId AND status = 'Pending'", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@debtorId", debtorId);
                            var val = cmd.ExecuteScalar();
                            outstanding = (val == null || val == DBNull.Value) ? 0.0 : Convert.ToDouble(val);
                        }

                        if (outstanding > 0.01)
                        {
                            throw new InvalidOperationException("لا يمكن حذف مدين لديه ديون مستحقة غير مسددة.");
                        }

                        // Delete payments and debts first (clean cascading manually)
                        using (var cmd = new SqliteCommand("DELETE FROM debt_payments WHERE debtorId = @debtorId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@debtorId", debtorId);
                            cmd.ExecuteNonQuery();
                        }

                        using (var cmd = new SqliteCommand("DELETE FROM debts WHERE debtorId = @debtorId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@debtorId", debtorId);
                            cmd.ExecuteNonQuery();
                        }

                        using (var cmd = new SqliteCommand("DELETE FROM debtors WHERE id = @debtorId", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@debtorId", debtorId);
                            cmd.ExecuteNonQuery();
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static List<Debt> GetDebtsByDebtor(int debtorId)
        {
            var list = new List<Debt>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = @"
                    SELECT d.id, d.debtorId, db.name, d.orderId, d.amount, d.remainingAmount, d.notes, d.createdAt, d.status
                    FROM debts d
                    JOIN debtors db ON d.debtorId = db.id
                    WHERE d.debtorId = @debtorId
                    ORDER BY d.createdAt DESC";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    cmd.Parameters.AddWithValue("@debtorId", debtorId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new Debt
                            {
                                Id = reader.GetInt32(0),
                                DebtorId = reader.GetInt32(1),
                                DebtorName = reader.GetString(2),
                                OrderId = reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3),
                                Amount = reader.GetDouble(4),
                                RemainingAmount = reader.GetDouble(5),
                                Notes = reader.IsDBNull(6) ? null : reader.GetString(6),
                                CreatedAt = reader.GetString(7),
                                Status = reader.GetString(8)
                            });
                        }
                    }
                }
            }
            return list;
        }

        public static List<DebtPayment> GetPaymentsByDebtor(int debtorId)
        {
            var list = new List<DebtPayment>();
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                string sql = @"
                    SELECT p.id, p.debtorId, db.name, p.debtId, p.amountPaid, p.paymentMethod, p.notes, p.paidAt
                    FROM debt_payments p
                    JOIN debtors db ON p.debtorId = db.id
                    WHERE p.debtorId = @debtorId
                    ORDER BY p.paidAt DESC";
                using (var cmd = new SqliteCommand(sql, connection))
                {
                    cmd.Parameters.AddWithValue("@debtorId", debtorId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new DebtPayment
                            {
                                Id = reader.GetInt32(0),
                                DebtorId = reader.GetInt32(1),
                                DebtorName = reader.GetString(2),
                                DebtId = reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3),
                                AmountPaid = reader.GetDouble(4),
                                PaymentMethod = reader.GetString(5),
                                Notes = reader.IsDBNull(6) ? null : reader.GetString(6),
                                PaidAt = reader.GetString(7)
                            });
                        }
                    }
                }
            }
            return list;
        }

        public static void RecordDebtPayment(int debtorId, int? debtId, double amount, string paymentMethod, string? notes, int? shiftId = null)
        {
            if (amount <= 0) return;

            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        long paymentId = 0;
                        string paidAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

                        // 1. Insert into debt_payments
                        using (var cmd = new SqliteCommand(@"
                            INSERT INTO debt_payments (debtorId, debtId, amountPaid, paymentMethod, notes, paidAt, shiftId)
                            VALUES (@debtorId, @debtId, @amount, @paymentMethod, @notes, @paidAt, @shiftId);
                            SELECT last_insert_rowid();", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@debtorId", debtorId);
                            cmd.Parameters.AddWithValue("@debtId", (object?)debtId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@amount", amount);
                            cmd.Parameters.AddWithValue("@paymentMethod", paymentMethod);
                            cmd.Parameters.AddWithValue("@notes", (object?)notes ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@paidAt", paidAt);
                            cmd.Parameters.AddWithValue("@shiftId", (object?)shiftId ?? DBNull.Value);
                            paymentId = (long)(cmd.ExecuteScalar() ?? 0L);
                        }

                        // 2. Update remainingAmount and status of debts
                        if (debtId.HasValue)
                        {
                            // Pay specific debt
                            using (var cmd = new SqliteCommand(@"
                                UPDATE debts 
                                SET remainingAmount = MAX(0, remainingAmount - @amountPaid),
                                    status = CASE WHEN remainingAmount - @amountPaid <= 0.01 THEN 'Paid' ELSE 'Pending' END
                                WHERE id = @debtId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@amountPaid", amount);
                                cmd.Parameters.AddWithValue("@debtId", debtId.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }
                        else
                        {
                            // General payment: distribute to oldest unpaid debts first
                            double remainingPayment = amount;

                            var unpaidDebts = new List<Tuple<int, double>>(); // Item1 = Id, Item2 = RemainingAmount
                            using (var cmd = new SqliteCommand("SELECT id, remainingAmount FROM debts WHERE debtorId = @debtorId AND status = 'Pending' ORDER BY createdAt ASC", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@debtorId", debtorId);
                                using (var reader = cmd.ExecuteReader())
                                {
                                    while (reader.Read())
                                    {
                                        unpaidDebts.Add(Tuple.Create(reader.GetInt32(0), reader.GetDouble(1)));
                                    }
                                }
                            }

                            foreach (var debt in unpaidDebts)
                            {
                                if (remainingPayment <= 0.001) break;

                                int dId = debt.Item1;
                                double dRemaining = debt.Item2;
                                double payAmount = Math.Min(remainingPayment, dRemaining);

                                using (var cmd = new SqliteCommand(@"
                                    UPDATE debts
                                    SET remainingAmount = remainingAmount - @payAmount,
                                        status = CASE WHEN remainingAmount - @payAmount <= 0.01 THEN 'Paid' ELSE 'Pending' END
                                    WHERE id = @debtId", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@payAmount", payAmount);
                                    cmd.Parameters.AddWithValue("@debtId", dId);
                                    cmd.ExecuteNonQuery();
                                }

                                remainingPayment -= payAmount;
                            }
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        public static void DeleteDebtPayment(int paymentId)
        {
            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        int debtorId = 0;
                        int? debtId = null;
                        double amountPaid = 0;

                        // 1. Get payment details
                        using (var cmd = new SqliteCommand("SELECT debtorId, debtId, amountPaid FROM debt_payments WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", paymentId);
                            using (var reader = cmd.ExecuteReader())
                            {
                                if (reader.Read())
                                {
                                    debtorId = reader.GetInt32(0);
                                    debtId = reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1);
                                    amountPaid = reader.GetDouble(2);
                                }
                                else
                                {
                                    throw new InvalidOperationException("لم يتم العثور على دفعة السداد المحددة.");
                                }
                            }
                        }

                        // 2. Delete the payment record
                        using (var cmd = new SqliteCommand("DELETE FROM debt_payments WHERE id = @id", connection, transaction))
                        {
                            cmd.Parameters.AddWithValue("@id", paymentId);
                            cmd.ExecuteNonQuery();
                        }

                        // 3. Revert debt outstanding amounts
                        if (debtId.HasValue)
                        {
                            // Revert specific debt
                            using (var cmd = new SqliteCommand(@"
                                UPDATE debts 
                                SET remainingAmount = remainingAmount + @amountPaid,
                                    status = 'Pending'
                                WHERE id = @debtId", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@amountPaid", amountPaid);
                                cmd.Parameters.AddWithValue("@debtId", debtId.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }
                        else
                        {
                            // Revert general payment: add back to debts starting from the newest paid ones first
                            double remainingRevert = amountPaid;

                            // We need to fetch debts for this debtor that have been paid or partially paid (i.e. remainingAmount < amount)
                            // Sort by createdAt DESC to revert the newest ones first
                            var paidDebts = new List<Tuple<int, double, double>>(); // Item1 = Id, Item2 = RemainingAmount, Item3 = OriginalAmount
                            using (var cmd = new SqliteCommand(@"
                                SELECT id, remainingAmount, amount 
                                FROM debts 
                                WHERE debtorId = @debtorId AND remainingAmount < amount
                                ORDER BY createdAt DESC", connection, transaction))
                            {
                                cmd.Parameters.AddWithValue("@debtorId", debtorId);
                                using (var reader = cmd.ExecuteReader())
                                {
                                    while (reader.Read())
                                    {
                                        paidDebts.Add(Tuple.Create(reader.GetInt32(0), reader.GetDouble(1), reader.GetDouble(2)));
                                    }
                                }
                            }

                            foreach (var debt in paidDebts)
                            {
                                if (remainingRevert <= 0.001) break;

                                int dId = debt.Item1;
                                double dRemaining = debt.Item2;
                                double dOriginal = debt.Item3;

                                double revertCapacity = dOriginal - dRemaining;
                                double revertAmount = Math.Min(remainingRevert, revertCapacity);

                                using (var cmd = new SqliteCommand(@"
                                    UPDATE debts
                                    SET remainingAmount = remainingAmount + @revertAmount,
                                        status = 'Pending'
                                    WHERE id = @debtId", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@revertAmount", revertAmount);
                                    cmd.Parameters.AddWithValue("@debtId", dId);
                                    cmd.ExecuteNonQuery();
                                }

                                remainingRevert -= revertAmount;
                            }
                        }



                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
        #endregion

        #region Audit Logging
        public static void LogAction(int userId, string username, string action, string details)
        {
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();
                    using (var cmd = new SqliteCommand("INSERT INTO audit_logs (userId, username, action, details, createdAt) VALUES (@userId, @username, @action, @details, @createdAt)", connection))
                    {
                        cmd.Parameters.AddWithValue("@userId", userId);
                        cmd.Parameters.AddWithValue("@username", username ?? string.Empty);
                        cmd.Parameters.AddWithValue("@action", action ?? string.Empty);
                        cmd.Parameters.AddWithValue("@details", details ?? string.Empty);
                        cmd.Parameters.AddWithValue("@createdAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to write audit log: {ex.Message}");
            }
        }

        public static List<AuditLog> GetAuditLogs(DateTime fromDate, DateTime toDate)
        {
            var list = new List<AuditLog>();
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();
                    string sql = @"
                        SELECT id, userId, username, action, details, createdAt 
                        FROM audit_logs 
                        WHERE createdAt BETWEEN @from AND @to 
                        ORDER BY createdAt DESC";
                    using (var cmd = new SqliteCommand(sql, connection))
                    {
                        cmd.Parameters.AddWithValue("@from", fromDate.Date.ToString("yyyy-MM-dd 00:00:00", System.Globalization.CultureInfo.InvariantCulture));
                        cmd.Parameters.AddWithValue("@to", toDate.Date.ToString("yyyy-MM-dd 23:59:59", System.Globalization.CultureInfo.InvariantCulture));
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                list.Add(new AuditLog
                                {
                                    Id = reader.GetInt32(0),
                                    UserId = reader.GetInt32(1),
                                    Username = reader.GetString(2),
                                    Action = reader.GetString(3),
                                    Details = reader.GetString(4),
                                    CreatedAt = reader.GetString(5)
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to fetch audit logs: {ex.Message}");
            }
            return list;
        }
        #region Date and Time Invariant Helpers
        private static DateTime ParseDateTimeSafely(string dateStr)
        {
            if (string.IsNullOrWhiteSpace(dateStr)) return DateTime.MinValue;
            
            // Try parsing with InvariantCulture
            if (DateTime.TryParse(dateStr, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
            {
                return dt;
            }
            
            // Fallback to standard parse
            if (DateTime.TryParse(dateStr, out var dtFallback))
            {
                return dtFallback;
            }

            // Fallback: convert Arabic-Indic digits to Latin
            try
            {
                string latinStr = ConvertArabicIndicDigitsToLatin(dateStr);
                if (DateTime.TryParse(latinStr, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dtLatin))
                {
                    return dtLatin;
                }
                if (DateTime.TryParse(latinStr, out var dtLatinFallback))
                {
                    return dtLatinFallback;
                }
            }
            catch { }
            
            return DateTime.MinValue;
        }

        private static string ConvertArabicIndicDigitsToLatin(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            var arabicDigits = new[] { '٠', '١', '٢', '٣', '٤', '٥', '٦', '٧', '٨', '٩' };
            var latinDigits = new[] { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' };
            var sb = new System.Text.StringBuilder(input.Length);
            foreach (char c in input)
            {
                int idx = Array.IndexOf(arabicDigits, c);
                if (idx >= 0)
                {
                    sb.Append(latinDigits[idx]);
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
        #endregion
        #endregion

        #region Database Maintenance and Archiving
        public static void RunIncrementalVacuum(int pages = 100)
        {
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();
                    using (var cmd = new SqliteCommand($"PRAGMA incremental_vacuum({pages});", connection))
                    {
                        cmd.ExecuteNonQuery();
                    }

                    // Flush WAL pages to main database file and truncate WAL file size on shift close
                    using (var cmdCkpt = new SqliteCommand("PRAGMA wal_checkpoint(TRUNCATE);", connection))
                    {
                        cmdCkpt.ExecuteNonQuery();
                    }

                    // Run weekly index rebuild and query optimization maintenance
                    RunWeeklyMaintenance();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to run incremental vacuum and checkpoint: {ex.Message}");
            }
        }

        public static void ArchiveOldData()
        {
            try
            {
                string archivePath = Path.Combine(DoubleShoter.Helpers.AppPaths.AppDataFolder, "double_shoter_archive.db");
                
                // Ensure app data folder exists
                var dir = Path.GetDirectoryName(archivePath);
                if (dir != null && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string cutoffDate = DateTime.Now.AddMonths(-6).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();

                    // Attach archive database
                    using (var attachCmd = new SqliteCommand("ATTACH DATABASE @archivePath AS archive;", connection))
                    {
                        attachCmd.Parameters.AddWithValue("@archivePath", archivePath);
                        attachCmd.ExecuteNonQuery();
                    }

                    try
                    {
                        // Create tables in archive database if they don't exist
                        string createArchiveTablesSql = @"
                            CREATE TABLE IF NOT EXISTS archive.orders (
                                id INTEGER PRIMARY KEY,
                                tableId INTEGER NOT NULL,
                                cashierId INTEGER NOT NULL,
                                itemsJson TEXT NOT NULL DEFAULT '[]',
                                total REAL NOT NULL,
                                paymentMethod TEXT NOT NULL DEFAULT 'Cash',
                                status TEXT NOT NULL DEFAULT 'Active',
                                createdAt TEXT NOT NULL,
                                completedAt TEXT NULL,
                                discount REAL DEFAULT 0
                            );

                            CREATE TABLE IF NOT EXISTS archive.shifts (
                                id INTEGER PRIMARY KEY,
                                cashierId INTEGER NOT NULL,
                                startTime TEXT NOT NULL,
                                endTime TEXT NULL,
                                startingCash REAL NOT NULL,
                                endingCash REAL NULL,
                                status TEXT NOT NULL DEFAULT 'Open',
                                expectedCash REAL DEFAULT 0,
                                shortageOverage REAL DEFAULT 0
                            );

                            CREATE TABLE IF NOT EXISTS archive.expenses (
                                id INTEGER PRIMARY KEY,
                                shiftId INTEGER NOT NULL,
                                amount REAL NOT NULL,
                                description TEXT NOT NULL,
                                createdAt TEXT NOT NULL,
                                inventoryItemId INTEGER NULL,
                                quantity REAL DEFAULT 0
                            );

                            CREATE TABLE IF NOT EXISTS archive.debts (
                                id INTEGER PRIMARY KEY,
                                debtorId INTEGER NOT NULL,
                                orderId INTEGER NULL,
                                amount REAL NOT NULL,
                                remainingAmount REAL NOT NULL,
                                notes TEXT NULL,
                                createdAt TEXT NOT NULL,
                                status TEXT NOT NULL DEFAULT 'Pending'
                            );

                            CREATE TABLE IF NOT EXISTS archive.debt_payments (
                                id INTEGER PRIMARY KEY,
                                debtorId INTEGER NOT NULL,
                                debtId INTEGER NULL,
                                amountPaid REAL NOT NULL,
                                paymentMethod TEXT NOT NULL DEFAULT 'Cash',
                                notes TEXT NULL,
                                paidAt TEXT NOT NULL,
                                shiftId INTEGER NULL
                            );

                            CREATE TABLE IF NOT EXISTS archive.audit_logs (
                                id INTEGER PRIMARY KEY,
                                userId INTEGER NOT NULL,
                                username TEXT NOT NULL,
                                action TEXT NOT NULL,
                                details TEXT NOT NULL,
                                createdAt TEXT NOT NULL
                            );
                        ";

                        using (var createCmd = new SqliteCommand(createArchiveTablesSql, connection))
                        {
                            createCmd.ExecuteNonQuery();
                        }

                        // Run the transfer inside a transaction
                        using (var transaction = connection.BeginTransaction())
                        {
                            try
                            {
                                // 1. Debt Payments
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.debt_payments 
                                    SELECT * FROM main.debt_payments 
                                    WHERE paidAt < @cutoff 
                                      AND (debtId IS NULL OR debtId IN (SELECT id FROM main.debts WHERE status = 'Paid' AND createdAt < @cutoff));
                                    
                                    DELETE FROM main.debt_payments 
                                    WHERE paidAt < @cutoff 
                                      AND (debtId IS NULL OR debtId IN (SELECT id FROM main.debts WHERE status = 'Paid' AND createdAt < @cutoff));
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                // 2. Debts
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.debts 
                                    SELECT * FROM main.debts 
                                    WHERE status = 'Paid' AND createdAt < @cutoff;
                                    
                                    DELETE FROM main.debts 
                                    WHERE status = 'Paid' AND createdAt < @cutoff;
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                // 3. Expenses
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.expenses 
                                    SELECT * FROM main.expenses 
                                    WHERE createdAt < @cutoff;
                                    
                                    DELETE FROM main.expenses 
                                    WHERE createdAt < @cutoff;
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                // 4. Orders
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.orders 
                                    SELECT * FROM main.orders 
                                    WHERE status IN ('Completed', 'Cancelled') 
                                      AND completedAt < @cutoff
                                      AND NOT EXISTS (
                                          SELECT 1 FROM main.debts 
                                          WHERE debts.orderId = orders.id 
                                            AND debts.status != 'Paid'
                                      );
                                    
                                    DELETE FROM main.orders 
                                    WHERE status IN ('Completed', 'Cancelled') 
                                      AND completedAt < @cutoff
                                      AND NOT EXISTS (
                                          SELECT 1 FROM main.debts 
                                          WHERE debts.orderId = orders.id 
                                            AND debts.status != 'Paid'
                                      );
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                // 5. Shifts
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.shifts 
                                    SELECT * FROM main.shifts 
                                    WHERE status = 'Closed' AND endTime < @cutoff;
                                    
                                    DELETE FROM main.shifts 
                                    WHERE status = 'Closed' AND endTime < @cutoff;
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                // 6. Audit Logs
                                using (var cmd = new SqliteCommand(@"
                                    INSERT OR IGNORE INTO archive.audit_logs 
                                    SELECT * FROM main.audit_logs 
                                    WHERE createdAt < @cutoff;
                                    
                                    DELETE FROM main.audit_logs 
                                    WHERE createdAt < @cutoff;
                                ", connection, transaction))
                                {
                                    cmd.Parameters.AddWithValue("@cutoff", cutoffDate);
                                    cmd.ExecuteNonQuery();
                                }

                                transaction.Commit();
                            }
                            catch (Exception ex)
                            {
                                transaction.Rollback();
                                System.Diagnostics.Debug.WriteLine($"Transaction failed in ArchiveOldData: {ex.Message}");
                                throw;
                            }
                        }
                    }
                    finally
                    {
                        // Detach archive database
                        using (var detachCmd = new SqliteCommand("DETACH DATABASE archive;", connection))
                        {
                            detachCmd.ExecuteNonQuery();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to archive old data: {ex.Message}");
            }
        }
        #endregion

    }

    public class FullSystemBackupData
    {
        public string DatabaseBase64 { get; set; } = string.Empty;
        public string SettingsJson { get; set; } = string.Empty;
        public Dictionary<string, string> Images { get; set; } = new Dictionary<string, string>();
    }
}


using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace FastIPGeoSearch
{
    /// <summary>
    /// Класс для хранения геоданных местоположения
    /// Содержит информацию о стране и штате/регионе
    /// </summary>
    public class GeoData
    {
        public string CountryCode { get; set; }
        public string CountryName { get; set; }
        public string StateCode { get; set; }
        public string StateName { get; set; }

        public GeoData(string countryCode, string countryName, string stateCode, string stateName)
        {
            CountryCode = countryCode;
            CountryName = countryName;
            StateCode = stateCode;
            StateName = stateName;
        }

        public GeoData()
        {
        }

        public override string ToString()
        {
            return $"Country: {CountryCode} ({CountryName}), State: {StateCode} ({StateName})";
        }
    }

    /// <summary>
    /// Структура для представления IPv6 адреса
    /// Хранит адрес как два 64-битных числа (High и Low части)
    /// Реализует IComparable для сравнения адресов
    /// </summary>
    public struct IPv6Address : IComparable<IPv6Address>
    {
        public ulong High { get; }  // Старшие 64 бита IPv6 адреса
        public ulong Low { get; }   // Младшие 64 бита IPv6 адреса

        public IPv6Address(ulong high, ulong low)
        {
            High = high;
            Low = low;
        }

        /// <summary>
        /// Конструктор из массива байт
        /// Преобразует 16-байтовый массив в структуру IPv6Address
        /// </summary>
        public IPv6Address(byte[] bytes)
        {
            if (bytes.Length != 16)
                throw new ArgumentException("Адрес IPv6 должен быть длиной 16 байт.");

            // Разбиваем на две 64-битные части
            High = BitConverter.ToUInt64(bytes, 0);
            Low = BitConverter.ToUInt64(bytes, 8);

            // Конвертируем порядок байтов при необходимости
            if (BitConverter.IsLittleEndian)
            {
                High = SwapEndian(High);
                Low = SwapEndian(Low);
            }
        }

        /// <summary>
        /// Меняет порядок байтов (big-endian <-> little-endian)
        /// </summary>
        private static ulong SwapEndian(ulong value)
        {
            return ((value & 0x00000000000000FFUL) << 56) |
                   ((value & 0x000000000000FF00UL) << 40) |
                   ((value & 0x0000000000FF0000UL) << 24) |
                   ((value & 0x00000000FF000000UL) << 8) |
                   ((value & 0x000000FF00000000UL) >> 8) |
                   ((value & 0x0000FF0000000000UL) >> 24) |
                   ((value & 0x00FF000000000000UL) >> 40) |
                   ((value & 0xFF00000000000000UL) >> 56);
        }

        /// <summary>
        /// Сравнение IPv6 адресов для сортировки и поиска
        /// </summary>
        public int CompareTo(IPv6Address other)
        {
            int highCompare = High.CompareTo(other.High);
            return highCompare != 0 ? highCompare : Low.CompareTo(other.Low);
        }

        // Операторы сравнения для удобства
        public static bool operator >=(IPv6Address left, IPv6Address right) => left.CompareTo(right) >= 0;
        public static bool operator <=(IPv6Address left, IPv6Address right) => left.CompareTo(right) <= 0;
        public static bool operator >(IPv6Address left, IPv6Address right) => left.CompareTo(right) > 0;
        public static bool operator <(IPv6Address left, IPv6Address right) => left.CompareTo(right) < 0;
    }

    /// <summary>
    /// Класс для представления диапазона IPv4 адресов
    /// Хранит начальный и конечный адреса диапазона в числовой форме
    /// </summary>
    public class IPRangev4
    {
        public uint Start { get; set; }    // Начальный адрес диапазона (uint представление)
        public uint End { get; set; }      // Конечный адрес диапазона (uint представление)
        public GeoData GeoData { get; set; } // Геоданные для этого диапазона

        public IPRangev4(uint start, uint end, GeoData geoData)
        {
            Start = start;
            End = end;
            GeoData = geoData;
        }
    }

    /// <summary>
    /// Класс для представления диапазона IPv6 адресов
    /// Аналогичен IPv4, но использует структуру IPv6Address
    /// </summary>
    public class IPRangev6
    {
        public IPv6Address Start { get; set; }
        public IPv6Address End { get; set; }
        public GeoData GeoData { get; set; }

        public IPRangev6(IPv6Address start, IPv6Address end, GeoData geoData)
        {
            Start = start;
            End = end;
            GeoData = geoData;
        }
    }

    /// <summary>
    /// Основной класс для быстрого поиска геолокации по IP
    /// Использует бинарный поиск по отсортированным диапазонам адресов
    /// </summary>
    public class FastIPGeoDatabase
    {
        private readonly List<IPRangev4> _ipv4Ranges; // Список диапазонов IPv4
        private readonly List<IPRangev6> _ipv6Ranges; // Список диапазонов IPv6
        private bool _isLoaded = false;               // Флаг загрузки данных

        public FastIPGeoDatabase()
        {
            _ipv4Ranges = new List<IPRangev4>();
            _ipv6Ranges = new List<IPRangev6>();
        }

        /// <summary>
        /// Загрузка геоданных из CSV файла
        /// Формат: CIDR,CountryCode,CountryName,StateCode,StateName
        /// </summary>
        public void LoadFromCsv(string filePath)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();

            if (!File.Exists(filePath))
                throw new FileNotFoundException($"CSV файл не найден: {filePath}");

            var lines = File.ReadAllLines(filePath);
            int loadedCount = 0;

            // Обрабатываем каждую строку CSV файла
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;

                var columns = ParseCsvLine(line);

                if (columns.Count >= 7)
                {
                    string cidr = columns[0];
                    string countryCode = columns[3];
                    string countryName = columns[4];
                    string stateCode = columns[5];
                    string stateName = columns[6];

                    var geoData = new GeoData(countryCode, countryName, stateCode, stateName);
                    if (AddNetwork(cidr, geoData))
                        loadedCount++;
                }
            }

            // Сортируем диапазоны для последующего бинарного поиска
            _ipv4Ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            _ipv6Ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            _isLoaded = true;

            timer.Stop();
            Console.WriteLine($"Загружено: {loadedCount} записей ({_ipv4Ranges.Count} IPv4, {_ipv6Ranges.Count} IPv6) ⚡{timer.ElapsedTicks} тиков");
        }

        /// <summary>
        /// Добавление сети в формате CIDR в базу данных
        /// </summary>
        private bool AddNetwork(string cidr, GeoData geoData)
        {
            try
            {
                var parts = cidr.Split('/');
                if (parts.Length != 2) return false;

                var ipAddress = IPAddress.Parse(parts[0]);
                var prefixLength = int.Parse(parts[1]);

                // Определяем тип адреса и добавляем в соответствующий список
                if (ipAddress.AddressFamily == AddressFamily.InterNetwork)
                {
                    AddIPv4Network(ipAddress, prefixLength, geoData);
                    return true;
                }
                else if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    AddIPv6Network(ipAddress, prefixLength, geoData);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка добавления сети {cidr}: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// Добавление IPv4 сети с расчетом диапазона адресов
        /// </summary>
        private void AddIPv4Network(IPAddress ipAddress, int prefixLength, GeoData geoData)
        {
            // Конвертируем IP адрес в 32-битное число
            var ipBytes = ipAddress.GetAddressBytes();
            uint ipNumber = ((uint)ipBytes[0] << 24) |
                           ((uint)ipBytes[1] << 16) |
                           ((uint)ipBytes[2] << 8) |
                           ipBytes[3];

            // Вычисляем маску сети и диапазон адресов
            uint mask = prefixLength == 32 ? 0xFFFFFFFFu : (0xFFFFFFFFu << (32 - prefixLength));
            uint start = ipNumber & mask;
            uint end = start | (~mask);

            _ipv4Ranges.Add(new IPRangev4(start, end, geoData));
        }

        /// <summary>
        /// Добавление IPv6 сети с расчетом диапазона адресов
        /// </summary>
        private void AddIPv6Network(IPAddress ipAddress, int prefixLength, GeoData geoData)
        {
            var ipBytes = ipAddress.GetAddressBytes();
            byte[] fullBytes = new byte[16];
            Array.Copy(ipBytes, fullBytes, ipBytes.Length);

            var ipNumber = new IPv6Address(fullBytes);
            var (start, end) = CalculateIPv6Range(ipNumber, prefixLength);

            _ipv6Ranges.Add(new IPRangev6(start, end, geoData));
        }

        /// <summary>
        /// Расчет диапазона адресов для IPv6 сети
        /// Обрабатывает разные случаи длины префикса
        /// </summary>
        private (IPv6Address start, IPv6Address end) CalculateIPv6Range(IPv6Address ip, int prefixLength)
        {
            if (prefixLength == 128)
                return (ip, ip);

            if (prefixLength <= 64)
            {
                // Префикс затрагивает только старшую часть
                ulong highMask = prefixLength == 0 ? 0UL : (0xFFFFFFFFFFFFFFFFUL << (64 - prefixLength));
                ulong startHigh = ip.High & highMask;
                ulong endHigh = ip.High | (~highMask);
                return (new IPv6Address(startHigh, 0UL), new IPv6Address(endHigh, 0xFFFFFFFFFFFFFFFFUL));
            }
            else
            {
                // Префикс затрагивает и младшую часть
                int lowPrefix = prefixLength - 64;
                ulong lowMask = lowPrefix == 0 ? 0UL : (0xFFFFFFFFFFFFFFFFUL << (64 - lowPrefix));
                ulong startLow = ip.Low & lowMask;
                ulong endLow = ip.Low | (~lowMask);
                return (new IPv6Address(ip.High, startLow), new IPv6Address(ip.High, endLow));
            }
        }

        /// <summary>
        /// Основной метод поиска геолокации по IP адресу
        /// </summary>
        public GeoData Find(IPAddress ipAddress)
        {
            if (!_isLoaded)
                throw new InvalidOperationException("База данных не загружена. Сначала вызовите LoadFromCsv.");

            // Определяем версию IP и вызываем соответствующий метод поиска
            if (ipAddress.AddressFamily == AddressFamily.InterNetwork)
                return FindIPv4(ipAddress);
            else if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6)
                return FindIPv6(ipAddress);

            return null;
        }

        private GeoData FindIPv4(IPAddress ipAddress)
        {
            // Конвертируем IP в число и ищем бинарным поиском
            var ipBytes = ipAddress.GetAddressBytes();
            uint ipNumber = ((uint)ipBytes[0] << 24) |
                           ((uint)ipBytes[1] << 16) |
                           ((uint)ipBytes[2] << 8) |
                           ipBytes[3];

            return BinarySearch(_ipv4Ranges, ipNumber);
        }

        private GeoData FindIPv6(IPAddress ipAddress)
        {
            var ipBytes = ipAddress.GetAddressBytes();
            byte[] fullBytes = new byte[16];
            Array.Copy(ipBytes, fullBytes, ipBytes.Length);

            var ipNumber = new IPv6Address(fullBytes);
            return BinarySearch(_ipv6Ranges, ipNumber);
        }

        /// <summary>
        /// Бинарный поиск по отсортированному списку IPv4 диапазонов
        /// Сложность: O(log n)
        /// </summary>
        private GeoData BinarySearch(List<IPRangev4> ranges, uint ipNumber)
        {
            int left = 0, right = ranges.Count - 1;

            while (left <= right)
            {
                int mid = left + (right - left) / 2;
                var range = ranges[mid];

                if (ipNumber >= range.Start && ipNumber <= range.End)
                    return range.GeoData;  // IP найден в этом диапазоне
                else if (ipNumber < range.Start)
                    right = mid - 1;  // Ищем в левой половине
                else
                    left = mid + 1;   // Ищем в правой половине
            }
            return null;  // IP не найден
        }

        /// <summary>
        /// Бинарный поиск по отсортированному списку IPv6 диапазонов
        /// </summary>
        private GeoData BinarySearch(List<IPRangev6> ranges, IPv6Address ipNumber)
        {
            int left = 0, right = ranges.Count - 1;

            while (left <= right)
            {
                int mid = left + (right - left) / 2;
                var range = ranges[mid];

                if (ipNumber >= range.Start && ipNumber <= range.End)
                    return range.GeoData;
                else if (ipNumber < range.Start)
                    right = mid - 1;
                else
                    left = mid + 1;
            }
            return null;
        }

        /// <summary>
        /// Парсинг строки CSV с поддержкой кавычек
        /// Обрабатывает запятые внутри quoted полей
        /// </summary>
        private List<string> ParseCsvLine(string line)
        {
            var columns = new List<string>();
            var current = "";
            var inQuotes = false;

            foreach (char c in line)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;  // Переключаем состояние внутри кавычек
                }
                else if (c == ',' && !inQuotes)
                {
                    columns.Add(current);  // Конец колонки
                    current = "";
                }
                else
                {
                    current += c;  // Добавляем символ к текущей колонке
                }
            }
            columns.Add(current);  // Добавляем последнюю колонку
            return columns;
        }

        /// <summary>
        /// Вывод статистики по штатам
        /// Показывает количество IPv4 и IPv6 диапазонов для каждого штата
        /// </summary>
        public void PrintStatistics()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var stateStats = new Dictionary<string, (int v4, int v6)>();

            // Собираем статистику по IPv4
            foreach (var range in _ipv4Ranges)
            {
                if (range.GeoData.StateCode != "Unknown")
                {
                    if (!stateStats.ContainsKey(range.GeoData.StateCode))
                        stateStats[range.GeoData.StateCode] = (0, 0);
                    var stats = stateStats[range.GeoData.StateCode];
                    stateStats[range.GeoData.StateCode] = (stats.v4 + 1, stats.v6);
                }
            }

            // Собираем статистику по IPv6
            foreach (var range in _ipv6Ranges)
            {
                if (range.GeoData.StateCode != "Unknown")
                {
                    if (!stateStats.ContainsKey(range.GeoData.StateCode))
                        stateStats[range.GeoData.StateCode] = (0, 0);
                    var stats = stateStats[range.GeoData.StateCode];
                    stateStats[range.GeoData.StateCode] = (stats.v4, stats.v6 + 1);
                }
            }

            timer.Stop();

            Console.WriteLine($"\n📊 Статистика по штатам ⚡{timer.ElapsedTicks} тиков:");
            Console.WriteLine(new string('═', 60));
            foreach (var stat in stateStats)
            {
                Console.WriteLine($"🏛️  {stat.Key}: {stat.Value.v4} IPv4, {stat.Value.v6} IPv6");
            }
        }
    }

    class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine("🌍 Быстрый поиск геолокации по IP");
            Console.WriteLine(new string('═', 50));

            try
            {
                var database = new FastIPGeoDatabase();
                string csvFile = "geo-US.csv";

                // Проверяем существование файла
                if (!File.Exists(csvFile))
                {
                    Console.WriteLine($"❌ Файл {csvFile} не найден!");
                    Console.WriteLine("📁 Убедитесь, что файл находится в папке с программой");
                    return;
                }

                Console.WriteLine("📥 Загрузка геоданных...");
                database.LoadFromCsv(csvFile);
                Console.WriteLine("✅ Геоданные загружены успешно!");

                database.PrintStatistics();

                Console.WriteLine($"\n🧪 Тестовые запросы для всех штатов:");
                Console.WriteLine(new string('─', 80));

                // Тестовые IP-адреса для всех штатов США
                var stateTestIPs = new Dictionary<string, string[]>
                {
                    // ... (тестовые данные для каждого штата)
                };

                // Тестируем по 1 IP для каждого штата
                foreach (var state in stateTestIPs)
                {
                    if (state.Value.Length > 0)
                    {
                        TestIPSearch(database, state.Value[0]);
                    }
                }

                // Тестируем неизвестные адреса (частные диапазоны)
                Console.WriteLine("\n🔍 Неизвестные адреса:");
                TestIPSearch(database, "192.168.1.1");
                TestIPSearch(database, "8.8.8.8");
                TestIPSearch(database, "10.0.0.1");

                Console.WriteLine(new string('═', 80));
                Console.WriteLine("\n🎯 Введите IP-адрес для поиска (или 'quit' для выхода):");

                // Интерактивный режим поиска
                while (true)
                {
                    Console.Write("\n🔍 IP: ");
                    string input = Console.ReadLine()?.Trim();

                    if (string.IsNullOrEmpty(input) || input.Equals("quit", StringComparison.OrdinalIgnoreCase))
                        break;

                    TestIPSearch(database, input);
                }

                Console.WriteLine("\n👋 До свидания!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"💥 Ошибка: {ex.Message}");
            }
        }

        /// <summary>
        /// Тестирование поиска для конкретного IP адреса
        /// Показывает результат и время выполнения
        /// </summary>
        static void TestIPSearch(FastIPGeoDatabase database, string ipString)
        {
            try
            {
                if (IPAddress.TryParse(ipString, out IPAddress ipAddress))
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var result = database.Find(ipAddress);
                    timer.Stop();

                    string ipType = ipAddress.AddressFamily == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
                    string icon = ipType == "IPv4" ? "📱" : "🖥️";

                    Console.Write($"{icon} {ipType}: {ipString,-20} → ");

                    if (result != null)
                    {
                        if (result.StateCode == "Unknown")
                            Console.WriteLine($"🌍 {result.CountryCode}, 🏛️ Неизвестен ⚡{timer.ElapsedTicks} тиков");
                        else
                            Console.WriteLine($"🌍 {result.CountryCode}, 🏛️ {result.StateCode} ⚡{timer.ElapsedTicks} тиков");
                    }
                    else
                    {
                        Console.WriteLine($"❌ Не найдено ⚡{timer.ElapsedTicks} тиков");
                    }
                }
                else
                {
                    Console.WriteLine($"⚠️ Неверный формат IP: {ipString}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"💥 Ошибка поиска {ipString}: {ex.Message}");
            }
        }
    }
}
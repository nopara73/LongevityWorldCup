using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public class ThreadsFillerPostLogService(DatabaseManager db)
    : FillerPostLogStore(db, "ThreadsFillerPostLog", SocialPlatform.Threads);

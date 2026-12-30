using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public class FacebookFillerPostLogService(DatabaseManager db)
    : FillerPostLogStore(db, "FacebookFillerPostLog", SocialPlatform.Facebook);

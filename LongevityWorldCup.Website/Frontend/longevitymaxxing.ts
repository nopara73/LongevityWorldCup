interface ChallengeQuote {
    context: string;
    text: string;
    athleteName: string;
    athleteSlug: string;
    sourceUrl: string;
    sourceName: string;
    kind: "watch" | "read" | "listen";
    format: string;
}

declare const EMBEDDED_CHALLENGE_QUOTES: Readonly<Record<string, readonly ChallengeQuote[]>>;

(function () {
    type HabitKey = "sleep" | "exercise" | "nutrition" | "vices";
    type IdentityScope = "signup" | "edit";
    type IdentityMode = "participant" | "athlete";
    type ParticipantTab = "checkin" | "profile" | "home";
    type AccessTab = "signup" | "signin";
    type QuoteBucket = HabitKey | "mindset";
    type ButtonWork = () => Promise<void>;
    type AnswerTone = "no" | "somewhat" | "yes";
    type CheckInMoment = "complete" | "saved" | "rollback";

    interface AnswerOption {
        tone: AnswerTone;
        label: string;
        value: number;
    }

    interface ChallengeQuestion {
        key: HabitKey;
        icon: string;
        title: string;
        text: string;
    }

    interface DaySummary {
        challengeDay: number;
        date: string;
    }

    interface DayCell {
        challengeDay: number;
        checkedIn: boolean;
        score: number | null;
        countsForScore: boolean;
        sleep: number | null;
        exercise: number | null;
        nutrition: number | null;
        vices: number | null;
    }

    interface DashboardCell extends DayCell {
        date: string;
    }

    interface CheckInImage {
        url: string;
        width: number;
        height: number;
    }



    interface MentionContext {
        start: number;
        end: number;
        query: string;
    }

    interface ParticipantMention {
        start: number;
        end: number;
        participant: LeaderboardRow;
    }

    interface CheckInDraft {
        sleep: number;
        exercise: number;
        nutrition: number;
        vices: number;
        note: string | null;
        images: CheckInImage[];
    }

    interface ProfileTimeZoneDraft {
        participantId: string;
        timeZoneId: string;
        saving: boolean;
        unconfirmed: boolean;
        error: string;
    }

    interface ProfilePictureDraft {
        participantId: string;
        file: File;
        preparedFile: File | null;
        previewUrl: string | null;
        uploading: boolean;
        error: string;
    }

    interface CheckInFormDraft {
        sleep: number | null;
        exercise: number | null;
        nutrition: number | null;
        vices: number | null;
        note: string;
        removedPhotoNames: string[];
    }

    interface CompleteCheckInFormDraft {
        sleep: number;
        exercise: number;
        nutrition: number;
        vices: number;
        note: string;
        removedPhotoNames: string[];
    }

    interface CheckInPayload {
        accessToken: string;
        challengeDay: number;
        sleep: number;
        exercise: number;
        nutrition: number;
        vices: number;
        note: string | null;
        submissionId: string;
        removedPhotoNames: string[];
    }

    type DiscussionPostEditPayload = Pick<CheckInPayload, "accessToken" | "challengeDay" | "removedPhotoNames"> & {
        originalNote: string;
        note: string;
    };

    interface EligibleDay {
        challengeDay: number;
        date: string;
        countsForScore: boolean;
        existing: CheckInDraft | null;
    }

    interface ParticipantNote {
        participantId: string;
        displayName: string;
        challengeDay: number;
        date: string;
        note: string | null;
        updatedAtUtc: string;
        lastActivityAtUtc?: string;
        replyCount?: number;
        images: CheckInImage[];
        replies?: DiscussionReply[];
        kind?: "check-in" | "participant-joined" | "announcement";
        systemPostId?: string | null;
        announcement?: DiscussionAnnouncement | null;
        advice?: AdviceThread | null;
    }

    interface AdvicePrompt {
        id: string; challengeDay: number; date: string; rawScore: number;
        baselineRawScore: number | null; version: number;
        characterLimit?: number;
        checkInNote?: string | null;
    }

    interface AdviceThread {
        id: string; story: string; publishedAtUtc: string; activeAdviceReplyId: string | null;
        replies: DiscussionReply[]; version: number; withdrawn: boolean;
        storyCharacterLimit?: number;
        betterAdviceParticipantIds?: string[];
    }

    interface DiscussionSystemPost {
        id: string;
        kind: "participant-joined" | "announcement";
        participantId: string;
        displayName: string;
        date: string;
        occurredAtUtc: string;
        lastActivityAtUtc: string;
        replyCount: number;
        replies: DiscussionReply[];
        announcement?: DiscussionAnnouncement | null;
    }

    interface DiscussionAnnouncement {
        eventId: string;
        title: string;
        content: string;
    }

    interface DiscussionReply {
        id: string;
        participantId: string;
        displayName: string;
        body: string;
        images?: CheckInImage[];
        createdAtUtc: string;
        editedAtUtc?: string | null;
        replyToId?: string | null;
        replyTo?: { displayName: string; body: string } | null;
        isAdvice?: boolean;
        adviceRootId?: string | null;
        adviceRank?: number | null;
        isArchived?: boolean;
        isDeleted?: boolean;
    }

    interface DiscussionReplyCacheEntry {
        byId: Map<string, DiscussionReply>;
        latestKnownReplyCount: number;
    }

    interface PendingPhotoPreview {
        file: File;
        figure: HTMLElement;
        remove: HTMLButtonElement;
        url: string;
    }

    interface DiscussionDraft {
        key: string;
        participantId: string;
        postParticipantId: string;
        challengeDay: number;
        systemPostId: string | null;
        displayName: string;
        editReplyId: string | null;
        originalBody: string;
        originalImages?: CheckInImage[];
        photoUploads?: EditPhotoUpload[];
        removedPhotoNames?: string[];
        photos?: File[];
        photoPreviews?: PendingPhotoPreview[];
        needsPhotos?: boolean;
        submittedPhotoSignature?: string;
        recoveringAdvicePhotos?: boolean;
        body: string;
        selectionStart: number;
        selectionEnd: number;
        replyId: string;
        submittedBody: string | null;
        submittedReplyToId?: string | null;
        replyToId?: string | null;
        replyTo?: { displayName: string; body: string } | null;
        error: string | null;
        errorKind?: "auth" | "network" | "validation" | null;
        notice?: string | null;
        returnReplyId?: string | null;
        returnToQuickReply?: boolean;
        isAdvice?: boolean;
        adviceRootId?: string | null;
    }

    interface DiscussionReplyPayload {
        accessToken: string;
        postParticipantId: string;
        challengeDay: number;
        body: string;
        replyId: string;
        systemPostId: string | null;
        replyToId: string | null;
        isAdvice?: boolean;
        adviceRootId?: string | null;
    }

    interface DiscussionReplyEditPayload {
        removedPhotoNames?: string[];
        accessToken: string;
        replyId: string;
        body: string;
        originalBody: string;
    }

    interface EditPhotoUpload { hash: string; id: string }

    interface DiscussionReplyDeletePayload {
        accessToken: string;
        replyId: string;
    }

    interface DiscussionReplyPagePayload {
        accessToken: string | null;
        postParticipantId: string;
        challengeDay: number;
        beforeCreatedAtUtc: string | null;
        beforeReplyId: string | null;
        systemPostId: string | null;
    }

    interface DiscussionReplyPage {
        readContext?: DiscussionReadContext | null;
        replies: DiscussionReply[];
        totalCount: number;
        latestReplyIds: string[];
        remainingEarlierReplyCount: number;
        hasEarlier: boolean;
        nextBeforeCreatedAtUtc: string | null;
        nextBeforeReplyId: string | null;
    }

    interface LeaderboardRow {
        participantId: string;
        rank?: number;
        hasFullMarks?: boolean;
        displayName: string;
        athleteUrl: string | null;
        profileImageUrl: string | null;
        checkedInDays: number;
        totalPoints: number;
        characterAllowance?: { challengePoints: number; ultimateLeagueAthletesBehind: number; limit: number };
        currentStreak: number;
        cells: DayCell[];
        badges: string[];
        latestCheckInAtUtc: string | null;
        challengeEmailsStopped: boolean;
        challengeInactive: boolean;
    }

    interface PodiumRow {
        placement: number;
        displayName: string;
        athleteUrl: string | null;
        profileImageUrl: string | null;
        checkedInDays: number;
        totalPoints: number;
    }

    interface PublicState {
        discussionSnapshot?: DiscussionFeedSnapshot | null;
        challengeName: string;
        phase: string;
        signupOpen: boolean;
        startDate: string;
        signupClosesAtUtc: string;
        endDate: string;
        durationDays: number;
        dailyMaxScore: number;
        scoringWindow?: { startDay: number; endDay: number; nextClosesAtUtc: string };
        days: DaySummary[];
        leaderboard: LeaderboardRow[];
        podium: PodiumRow[];
        notes: ParticipantNote[];
        systemDiscussionPosts?: DiscussionSystemPost[];
        slackInviteUrl: string;
        slackRoomUrl: string | null;
    }

    interface ParticipantSummary {
        id: string;
        email: string;
        displayName: string;
        timeZoneId: string;
        athleteSlug: string | null;
        athleteUrl: string | null;
        profileImageUrl: string | null;
        challengeEmailsStopped: boolean;
        challengeInactive: boolean;
        daysIn: number;
    }

    interface GardenHabitState {
        yesCount: number;
        noCount: number;
        vitality: number;
    }

    interface GardenState {
        checkedInDays: number;
        sleep: GardenHabitState;
        exercise: GardenHabitState;
        nutrition: GardenHabitState;
        vices: GardenHabitState;
    }

    interface PlantProjection {
        yesCount: number;
        noCount: number;
        vitality: number;
    }

    interface ParticipantState {
        replyMediaWaitSeconds?: number;
        systemDiscussionPosts?: DiscussionSystemPost[];
        discussionSnapshot?: DiscussionFeedSnapshot | null;
        readContext?: DiscussionReadContext | null;
        public: PublicState;
        participant: ParticipantSummary;
        eligibleDays: EligibleDay[];
        notes: ParticipantNote[];
        garden: GardenState;
        pendingAdvicePrompt?: AdvicePrompt | null;
        updatedDiscussionThread?: ParticipantNote | null;
        savedReplyId?: string | null;
        deletedReplyId?: string | null;
    }

    interface EmailActionResult {
        success: true;
        message: string;
    }

    interface AccessResult {
        accessToken: string;
        state: ParticipantState;
    }

    interface ParticipantNotice {
        message: string;
        isError: boolean;
    }

    interface LeaderboardDayWindow {
        days: DaySummary[];
        pageIndex: number;
        pageCount: number;
        mobile: boolean;
    }

    interface DiscussionFeedCursor {
        rankingRevision?: number | null;
        readSnapshotRevision?: number | null;
        hasPersonalUnread?: boolean;
        latestRelevantAtUnixMs?: number;
        rankedAtUnixMs: number;
        score: number;
        activityAtUnixMs: number;
        challengeDay: number;
        participantId: string;
        systemPostId: string | null;
        needsAdvice?: boolean;
    }

    interface DiscussionSearchHit {
        thread: { participantId: string; challengeDay: number; systemPostId: string | null };
        displayName: string;
        excerpt: string;
        replyId: string | null;
        replyAuthor: string | null;
        replyCount: number;
        lastActivityAtUtc: string;
        needsAdvice: boolean;
        isUnread: boolean;
        inRemarks: boolean;
        isAnnouncement: boolean;
    }

    interface DiscussionFeedPage {
        readContext?: DiscussionReadContext | null;
        threads: { note: ParticipantNote | null; systemPost: DiscussionSystemPost | null }[];
        nextCursor: DiscussionFeedCursor | null;
    }

    interface DiscussionFeedSnapshot {
        keys: { participantId: string; challengeDay: number; systemPostId?: string | null }[];
        nextCursor: DiscussionFeedCursor | null;
    }

    interface DiscussionUnreadThread {
        participantId: string;
        challengeDay: number;
        systemPostId: string | null;
        unreadCount: number;
        firstUnreadReplyId: string | null;
        hasOpeningMention: boolean;
        latestRelevantAtUnixMs: number;
        notifications: { id: string; sourceReplyId: string | null; createdRevision: number }[];
    }

    interface DiscussionReadContext { activityRevision: number; threads: DiscussionUnreadThread[]; }
    interface DiscussionReadResult { acknowledgedIds: string[]; readContext: DiscussionReadContext; }
    interface DiscussionThreadResult {
        note: ParticipantNote | null;
        systemPost: DiscussionSystemPost | null;
        readContext?: DiscussionReadContext | null;
    }

    interface DashboardCategory {
        key: HabitKey;
        label: string;
        icon: string;
        tone: string;
    }

    interface CategorySummary {
        category: DashboardCategory;
        total: number;
        max: number;
        rate: number;
    }

    interface HabitBreakdownItem {
        key: HabitKey;
        label: string;
        short: string;
        value: number;
    }

    interface AthleteOption {
        name: string;
        legalName: string;
        slug: string;
        profilePic: string;
    }

    interface AthleteSelectorController {
        input: HTMLInputElement;
        refreshDirectory: () => void;
        clear: () => void;
        getPayload: () => string | null;
        getSelectedName: () => string;
        setValue: (value: string) => void;
    }

    interface DateOfBirthParts {
        Year: number;
        Month: number;
        Day: number;
    }

    interface BiomarkerEntry {
        Date: string;
        Wbc1000cellsuL: number | null;
        LymPc: number | null;
        NeutrophilPc: number | null;
        MonocytePc: number | null;
        Rbc10e12L: number | null;
        McvFL: number | null;
        MchPg: number | null;
        RdwPc: number | null;
        AlbGL: number | null;
        AltUL: number | null;
        AlpUL: number | null;
        GgtUL: number | null;
        UreaMmolL: number | null;
        CreatUmolL: number | null;
        CystatinCMgL: number | null;
        GluMmolL: number | null;
        Hba1cMmolMol: number | null;
        CholesterolMmolL: number | null;
        ApoA1GL: number | null;
        CrpMgL: number | null;
        ShbgNmolL: number | null;
        VitaminDNmolL: number | null;
    }

    interface CompletePhenoBiomarkerEntry extends BiomarkerEntry {
        Wbc1000cellsuL: number;
        LymPc: number;
        McvFL: number;
        RdwPc: number;
        AlbGL: number;
        AlpUL: number;
        CreatUmolL: number;
        GluMmolL: number;
        CrpMgL: number;
    }

    interface CompleteBortzBiomarkerEntry extends CompletePhenoBiomarkerEntry {
        NeutrophilPc: number;
        MonocytePc: number;
        Rbc10e12L: number;
        MchPg: number;
        AltUL: number;
        GgtUL: number;
        UreaMmolL: number;
        CystatinCMgL: number;
        Hba1cMmolMol: number;
        CholesterolMmolL: number;
        ApoA1GL: number;
        ShbgNmolL: number;
        VitaminDNmolL: number;
    }

    interface AthleteRecord {
        Name?: string;
        DisplayName?: string;
        AthleteSlug?: string;
        ProfilePic?: string;
        ProfilePicLeaderboardThumb?: string;
        ProfilePicThumb?: string;
        DateOfBirth?: DateOfBirthParts;
        Biomarkers?: BiomarkerEntry[];
        Division?: string;
        ExclusiveLeague?: string | null;
        CrowdAge?: number | null;
        CrowdCount?: number | null;
        PhenoAgeImprovementFromWorst?: number | null;
        BortzAgeImprovementFromWorst?: number | null;
    }

    interface QuoteAthlete {
        name: string;
        legalName: string;
        slug: string;
        profilePic: string;
        dateOfBirth: Date;
        chronologicalAge: number;
        crowdAge: number | null;
        generation: string;
        division: string;
        exclusiveLeague: string;
        rank?: number | null;
        ageReduction: number | null;
        ageReductionPercent: number | null;
        lowestPhenoAge: number;
        chronoAtLowestPhenoAge: number;
        bortzAgeReduction: number | null;
        lowestBortzAge: number | null;
        chronoAtLowestBortzAge: number | null;
        phenoAgeImprovement: number | null;
        bortzAgeImprovement: number | null;
        crowdAgeReduction: number | null;
        crowdCount: number;
        bestRankCandidates: QuoteRankCandidate[];
    }

    interface QuoteRankCandidate {
        key: string;
        rank: number;
        leagueName: string;
        leagueLabel: string;
        leagueLabelHtml: string | null;
        leagueType: string;
        href: string | null;
        targetBlank: boolean;
        tiePriority: number;
    }

    interface QuoteRankCandidateInput {
        rank?: number | null;
        leagueName?: string | null;
        leagueLabel?: string | null;
        leagueLabelHtml?: string | null;
        leagueType?: string | null;
        href?: string | null;
        targetBlank?: boolean;
        tiePriority?: number;
    }

    interface QuoteSubmissionAge {
        submittedAt: Date;
        index: number;
    }

    interface QuotePhenoStats {
        lowestPhenoAge: number;
        chronoAtLowestPhenoAge: number;
        ageReduction: number | null;
        ageReductionPercent: number | null;
        phenoAgeImprovement: number | null;
    }

    interface QuoteBortzStats {
        lowestBortzAge: number | null;
        chronoAtLowestBortzAge: number | null;
        bortzAgeReduction: number | null;
        bortzAgeImprovement: number | null;
    }

    interface PhenoAgeApi {
        calculatePhenoAge(values: number[]): number;
    }

    interface BortzAgeApi {
        calculateBortzAge(age: number, values: number[]): number;
    }

    interface SharedWindowApi {
        PhenoAge?: PhenoAgeApi;
        BortzAge?: BortzAgeApi;
        calculateAgeAtDate?: (birthDate: Date, atDate: Date) => number;
        getGeneration?: (birthYear: number) => string;
        slugifyName?: (name: string, encode?: boolean) => string;
    }

    interface RefreshPublicOptions {
        keepParticipant?: boolean;
    }

    const STORAGE_KEY = "lmxAccessToken";
    const API = "/api/longevitymaxxing";
    const REQUEST_TIMEOUT_MS = 65000;
    const CHECK_IN_RECOVERY_WINDOW_MS = 30000;
    const CHECK_IN_RECOVERY_DELAYS_MS = [0, 1000, 3000, 6000, 10000];
    const CALL_ACTIVE_WINDOW_MS = 90 * 60 * 1000;
    const ANSWERS: readonly AnswerOption[] = [
        { tone: "no", label: "No", value: 0 },
        { tone: "somewhat", label: "Somewhat", value: 1 },
        { tone: "yes", label: "Yes", value: 2 }
    ];
    const MAX_NOTE_PHOTOS = 4;
    const MAX_NOTE_MENTIONS = 5;
    const supportsContentFieldSizing = CSS.supports("field-sizing", "content");
    const DISCUSSION_BATCH_SIZE = 10;
    const DISCUSSION_AUTO_BATCHES = 3;
    const DISCUSSION_FEED_STORAGE_KEY = "lmxDiscussionFeedAdviceV2";
    const DISCUSSION_THREAD_LIMIT = 100;
    const PLANT_LEAF_CAPACITY = 64;
    const PLANT_BUD_CAPACITY = 12;
    const PLANT_YES_GROWTH_RATE = 0.025;
    const PLANT_NO_RETENTION_RATE = 0.65;
    const NOTE_PHOTO_MAX_DIMENSION = 1600;
    const LEADERBOARD_SCORING_WINDOW_DAYS = 14;
    const MOBILE_LEADERBOARD_QUERY = "(max-width: 760px)";
    const MOBILE_DISCUSSION_ACTIONS_QUERY = "(max-width: 480px)";
    const QUESTIONS: readonly ChallengeQuestion[] = [
        { key: "sleep", icon: "fa-moon", title: "Sleep", text: "Did you set yourself up for good sleep last night?" },
        { key: "exercise", icon: "fa-dumbbell", title: "Exercise", text: "Did you challenge or intentionally rest your body yesterday?" },
        { key: "nutrition", icon: "fa-bowl-food", title: "Nutrition", text: "Did you do what you reasonably could yesterday to eat in a way you consider healthy?" },
        { key: "vices", icon: "fa-shield-halved", title: "Vices", text: "Were your vices under control yesterday?" }
    ];
    const LMX_QUOTES: Readonly<Record<QuoteBucket, readonly ChallengeQuote[]>> = EMBEDDED_CHALLENGE_QUOTES;
    const CROWD_AGE_LEADERBOARD_MINIMUM_GUESS_COUNT = 100;
    const ATHLETE_PLACEHOLDER_IMAGE = document.querySelector<HTMLMetaElement>('meta[name="lwc-athlete-placeholder"]')?.content
        || "/assets/content-images/play-athlete-placeholder.webp";
    const FALLBACK_TIME_ZONES = [
        "UTC",
        "Europe/London",
        "Europe/Berlin",
        "Europe/Budapest",
        "Europe/Athens",
        "Asia/Jerusalem",
        "Asia/Dubai",
        "Asia/Kolkata",
        "Asia/Bangkok",
        "Asia/Singapore",
        "Asia/Tokyo",
        "Australia/Sydney",
        "Pacific/Auckland",
        "America/St_Johns",
        "America/Halifax",
        "America/New_York",
        "America/Chicago",
        "America/Denver",
        "America/Los_Angeles",
        "America/Anchorage",
        "Pacific/Honolulu",
        "America/Mexico_City",
        "America/Bogota",
        "America/Lima",
        "America/Sao_Paulo",
        "America/Argentina/Buenos_Aires"
    ];
    // Generated from IANA tzdb 2026c zone.tab so every listed location retains its country.
const TIME_ZONE_COUNTRY_DATA = "Europe/Andorra=AD|Asia/Dubai=AE|Asia/Kabul=AF|America/Antigua=AG|America/Anguilla=AI|Europe/Tirane=AL|Asia/Yerevan=AM|Africa/Luanda=AO|Antarctica/McMurdo=AQ|Antarctica/Casey=AQ|Antarctica/Davis=AQ|Antarctica/DumontDUrville=AQ|Antarctica/Mawson=AQ|Antarctica/Palmer=AQ|Antarctica/Rothera=AQ|Antarctica/Syowa=AQ|Antarctica/Troll=AQ|Antarctica/Vostok=AQ|America/Argentina/Buenos_Aires=AR|America/Argentina/Cordoba=AR|America/Argentina/Salta=AR|America/Argentina/Jujuy=AR|America/Argentina/Tucuman=AR|America/Argentina/Catamarca=AR|America/Argentina/La_Rioja=AR|America/Argentina/San_Juan=AR|America/Argentina/Mendoza=AR|America/Argentina/San_Luis=AR|America/Argentina/Rio_Gallegos=AR|America/Argentina/Ushuaia=AR|Pacific/Pago_Pago=AS|Europe/Vienna=AT|Australia/Lord_Howe=AU|Antarctica/Macquarie=AU|Australia/Hobart=AU|Australia/Melbourne=AU|Australia/Sydney=AU|Australia/Broken_Hill=AU|Australia/Brisbane=AU|Australia/Lindeman=AU|Australia/Adelaide=AU|Australia/Darwin=AU|Australia/Perth=AU|Australia/Eucla=AU|America/Aruba=AW|Europe/Mariehamn=AX|Asia/Baku=AZ|Europe/Sarajevo=BA|America/Barbados=BB|Asia/Dhaka=BD|Europe/Brussels=BE|Africa/Ouagadougou=BF|Europe/Sofia=BG|Asia/Bahrain=BH|Africa/Bujumbura=BI|Africa/Porto-Novo=BJ|America/St_Barthelemy=BL|Atlantic/Bermuda=BM|Asia/Brunei=BN|America/La_Paz=BO|America/Kralendijk=BQ|America/Noronha=BR|America/Belem=BR|America/Fortaleza=BR|America/Recife=BR|America/Araguaina=BR|America/Maceio=BR|America/Bahia=BR|America/Sao_Paulo=BR|America/Campo_Grande=BR|America/Cuiaba=BR|America/Santarem=BR|America/Porto_Velho=BR|America/Boa_Vista=BR|America/Manaus=BR|America/Eirunepe=BR|America/Rio_Branco=BR|America/Nassau=BS|Asia/Thimphu=BT|Africa/Gaborone=BW|Europe/Minsk=BY|America/Belize=BZ|America/St_Johns=CA|America/Halifax=CA|America/Glace_Bay=CA|America/Moncton=CA|America/Goose_Bay=CA|America/Blanc-Sablon=CA|America/Toronto=CA|America/Iqaluit=CA|America/Atikokan=CA|America/Winnipeg=CA|America/Resolute=CA|America/Rankin_Inlet=CA|America/Regina=CA|America/Swift_Current=CA|America/Edmonton=CA|America/Cambridge_Bay=CA|America/Inuvik=CA|America/Vancouver=CA|America/Creston=CA|America/Dawson_Creek=CA|America/Fort_Nelson=CA|America/Whitehorse=CA|America/Dawson=CA|Indian/Cocos=CC|Africa/Kinshasa=CD|Africa/Lubumbashi=CD|Africa/Bangui=CF|Africa/Brazzaville=CG|Europe/Zurich=CH|Africa/Abidjan=CI|Pacific/Rarotonga=CK|America/Santiago=CL|America/Coyhaique=CL|America/Punta_Arenas=CL|Pacific/Easter=CL|Africa/Douala=CM|Asia/Shanghai=CN|Asia/Urumqi=CN|America/Bogota=CO|America/Costa_Rica=CR|America/Havana=CU|Atlantic/Cape_Verde=CV|America/Curacao=CW|Indian/Christmas=CX|Asia/Nicosia=CY|Asia/Famagusta=CY|Europe/Prague=CZ|Europe/Berlin=DE|Europe/Busingen=DE|Africa/Djibouti=DJ|Europe/Copenhagen=DK|America/Dominica=DM|America/Santo_Domingo=DO|Africa/Algiers=DZ|America/Guayaquil=EC|Pacific/Galapagos=EC|Europe/Tallinn=EE|Africa/Cairo=EG|Africa/El_Aaiun=EH|Africa/Asmara=ER|Europe/Madrid=ES|Africa/Ceuta=ES|Atlantic/Canary=ES|Africa/Addis_Ababa=ET|Europe/Helsinki=FI|Pacific/Fiji=FJ|Atlantic/Stanley=FK|Pacific/Chuuk=FM|Pacific/Pohnpei=FM|Pacific/Kosrae=FM|Atlantic/Faroe=FO|Europe/Paris=FR|Africa/Libreville=GA|Europe/London=GB|America/Grenada=GD|Asia/Tbilisi=GE|America/Cayenne=GF|Europe/Guernsey=GG|Africa/Accra=GH|Europe/Gibraltar=GI|America/Nuuk=GL|America/Danmarkshavn=GL|America/Scoresbysund=GL|America/Thule=GL|Africa/Banjul=GM|Africa/Conakry=GN|America/Guadeloupe=GP|Africa/Malabo=GQ|Europe/Athens=GR|Atlantic/South_Georgia=GS|America/Guatemala=GT|Pacific/Guam=GU|Africa/Bissau=GW|America/Guyana=GY|Asia/Hong_Kong=HK|America/Tegucigalpa=HN|Europe/Zagreb=HR|America/Port-au-Prince=HT|Europe/Budapest=HU|Asia/Jakarta=ID|Asia/Pontianak=ID|Asia/Makassar=ID|Asia/Jayapura=ID|Europe/Dublin=IE|Asia/Jerusalem=IL|Europe/Isle_of_Man=IM|Asia/Kolkata=IN|Indian/Chagos=IO|Asia/Baghdad=IQ|Asia/Tehran=IR|Atlantic/Reykjavik=IS|Europe/Rome=IT|Europe/Jersey=JE|America/Jamaica=JM|Asia/Amman=JO|Asia/Tokyo=JP|Africa/Nairobi=KE|Asia/Bishkek=KG|Asia/Phnom_Penh=KH|Pacific/Tarawa=KI|Pacific/Kanton=KI|Pacific/Kiritimati=KI|Indian/Comoro=KM|America/St_Kitts=KN|Asia/Pyongyang=KP|Asia/Seoul=KR|Asia/Kuwait=KW|America/Cayman=KY|Asia/Almaty=KZ|Asia/Qyzylorda=KZ|Asia/Qostanay=KZ|Asia/Aqtobe=KZ|Asia/Aqtau=KZ|Asia/Atyrau=KZ|Asia/Oral=KZ|Asia/Vientiane=LA|Asia/Beirut=LB|America/St_Lucia=LC|Europe/Vaduz=LI|Asia/Colombo=LK|Africa/Monrovia=LR|Africa/Maseru=LS|Europe/Vilnius=LT|Europe/Luxembourg=LU|Europe/Riga=LV|Africa/Tripoli=LY|Africa/Casablanca=MA|Europe/Monaco=MC|Europe/Chisinau=MD|Europe/Podgorica=ME|America/Marigot=MF|Indian/Antananarivo=MG|Pacific/Majuro=MH|Pacific/Kwajalein=MH|Europe/Skopje=MK|Africa/Bamako=ML|Asia/Yangon=MM|Asia/Ulaanbaatar=MN|Asia/Hovd=MN|Asia/Macau=MO|Pacific/Saipan=MP|America/Martinique=MQ|Africa/Nouakchott=MR|America/Montserrat=MS|Europe/Malta=MT|Indian/Mauritius=MU|Indian/Maldives=MV|Africa/Blantyre=MW|America/Mexico_City=MX|America/Cancun=MX|America/Merida=MX|America/Monterrey=MX|America/Matamoros=MX|America/Chihuahua=MX|America/Ciudad_Juarez=MX|America/Ojinaga=MX|America/Mazatlan=MX|America/Bahia_Banderas=MX|America/Hermosillo=MX|America/Tijuana=MX|Asia/Kuala_Lumpur=MY|Asia/Kuching=MY|Africa/Maputo=MZ|Africa/Windhoek=NA|Pacific/Noumea=NC|Africa/Niamey=NE|Pacific/Norfolk=NF|Africa/Lagos=NG|America/Managua=NI|Europe/Amsterdam=NL|Europe/Oslo=NO|Asia/Kathmandu=NP|Pacific/Nauru=NR|Pacific/Niue=NU|Pacific/Auckland=NZ|Pacific/Chatham=NZ|Asia/Muscat=OM|America/Panama=PA|America/Lima=PE|Pacific/Tahiti=PF|Pacific/Marquesas=PF|Pacific/Gambier=PF|Pacific/Port_Moresby=PG|Pacific/Bougainville=PG|Asia/Manila=PH|Asia/Karachi=PK|Europe/Warsaw=PL|America/Miquelon=PM|Pacific/Pitcairn=PN|America/Puerto_Rico=PR|Asia/Gaza=PS|Asia/Hebron=PS|Europe/Lisbon=PT|Atlantic/Madeira=PT|Atlantic/Azores=PT|Pacific/Palau=PW|America/Asuncion=PY|Asia/Qatar=QA|Indian/Reunion=RE|Europe/Bucharest=RO|Europe/Belgrade=RS|Europe/Kaliningrad=RU|Europe/Moscow=RU|Europe/Simferopol=UA|Europe/Kirov=RU|Europe/Volgograd=RU|Europe/Astrakhan=RU|Europe/Saratov=RU|Europe/Ulyanovsk=RU|Europe/Samara=RU|Asia/Yekaterinburg=RU|Asia/Omsk=RU|Asia/Novosibirsk=RU|Asia/Barnaul=RU|Asia/Tomsk=RU|Asia/Novokuznetsk=RU|Asia/Krasnoyarsk=RU|Asia/Irkutsk=RU|Asia/Chita=RU|Asia/Yakutsk=RU|Asia/Khandyga=RU|Asia/Vladivostok=RU|Asia/Ust-Nera=RU|Asia/Magadan=RU|Asia/Sakhalin=RU|Asia/Srednekolymsk=RU|Asia/Kamchatka=RU|Asia/Anadyr=RU|Africa/Kigali=RW|Asia/Riyadh=SA|Pacific/Guadalcanal=SB|Indian/Mahe=SC|Africa/Khartoum=SD|Europe/Stockholm=SE|Asia/Singapore=SG|Atlantic/St_Helena=SH|Europe/Ljubljana=SI|Arctic/Longyearbyen=SJ|Europe/Bratislava=SK|Africa/Freetown=SL|Europe/San_Marino=SM|Africa/Dakar=SN|Africa/Mogadishu=SO|America/Paramaribo=SR|Africa/Juba=SS|Africa/Sao_Tome=ST|America/El_Salvador=SV|America/Lower_Princes=SX|Asia/Damascus=SY|Africa/Mbabane=SZ|America/Grand_Turk=TC|Africa/Ndjamena=TD|Indian/Kerguelen=TF|Africa/Lome=TG|Asia/Bangkok=TH|Asia/Dushanbe=TJ|Pacific/Fakaofo=TK|Asia/Dili=TL|Asia/Ashgabat=TM|Africa/Tunis=TN|Pacific/Tongatapu=TO|Europe/Istanbul=TR|America/Port_of_Spain=TT|Pacific/Funafuti=TV|Asia/Taipei=TW|Africa/Dar_es_Salaam=TZ|Europe/Kyiv=UA|Africa/Kampala=UG|Pacific/Midway=UM|Pacific/Wake=UM|America/New_York=US|America/Detroit=US|America/Kentucky/Louisville=US|America/Kentucky/Monticello=US|America/Indiana/Indianapolis=US|America/Indiana/Vincennes=US|America/Indiana/Winamac=US|America/Indiana/Marengo=US|America/Indiana/Petersburg=US|America/Indiana/Vevay=US|America/Chicago=US|America/Indiana/Tell_City=US|America/Indiana/Knox=US|America/Menominee=US|America/North_Dakota/Center=US|America/North_Dakota/New_Salem=US|America/North_Dakota/Beulah=US|America/Denver=US|America/Boise=US|America/Phoenix=US|America/Los_Angeles=US|America/Anchorage=US|America/Juneau=US|America/Sitka=US|America/Metlakatla=US|America/Yakutat=US|America/Nome=US|America/Adak=US|Pacific/Honolulu=US|America/Montevideo=UY|Asia/Samarkand=UZ|Asia/Tashkent=UZ|Europe/Vatican=VA|America/St_Vincent=VC|America/Caracas=VE|America/Tortola=VG|America/St_Thomas=VI|Asia/Ho_Chi_Minh=VN|Pacific/Efate=VU|Pacific/Wallis=WF|Pacific/Apia=WS|Asia/Aden=YE|Indian/Mayotte=YT|Africa/Johannesburg=ZA|Africa/Lusaka=ZM|Africa/Harare=ZW";

    let publicState: PublicState | null = null;
    let participantState: ParticipantState | null = null;
    let replyMediaTimer = 0;
    let pointerGesture = false;
    const pendingPointerBlurClosers = new Set<() => void>();
    let stateAcceptanceGeneration = 0;
    let discussionReadOwner: string | null = null;
    let discussionReadRevision = -1;
    const discussionUnread = new Map<string, DiscussionUnreadThread>();
    const discussionThreadReadRevisions = new Map<string, number>();
    const discussionReadHolds = new Map<string, number>();
    const discussionReadPending = new Set<string>();
    const unavailableDiscussionThreads = new Set<string>();
    let discussionStateRefreshPromise: Promise<void> | null = null;
    let accessToken = safeStorageGet(STORAGE_KEY);
    let signupSubmitted = false;
    let selectedCheckInDay: number | null = null;
    const pendingNotePhotos = new Map<string, File[]>();
    const pendingNotePreviews = new Map<string, PendingPhotoPreview[]>();
    const preparedDiscussionPhotos = new WeakMap<File, Promise<File>>();
    const youtubePreviews = new Map<string, { preview?: YouTubePreview | null; expiresAt: number; promise: Promise<YouTubePreview | null> }>();
    const checkInDrafts = new Map<string, Partial<CheckInFormDraft>>();
    const discussionPostEditors = new Map<string, HTMLFormElement>();
    const adviceStoryEditors = new Map<string, { form: HTMLFormElement; refresh: () => void }>();
    const renderedCheckInDays = new WeakMap<HTMLFormElement, string>();
    const checkInResetUndo = new Map<string, { edits: Partial<CheckInFormDraft>; photos: File[] }>();
    const checkInErrors = new Map<string, { label: "Not saved" | "Save unconfirmed" | "Saved"; message: string }>();
    interface CheckInReceipt { received: boolean; photoNames: string[] }
    interface CheckInSubmission {
        id: string;
        values: string;
        photos: File[];
        savedPhotoCount: number;
        previouslySavedPhotos: Map<File, string | undefined>;
        confirmedRemovals: Set<string>;
        removedPhotoNames: string[];
        receipt: "unchecked" | "unknown" | CheckInReceipt;
    }
    const checkInSubmissions = new Map<string, CheckInSubmission>();
    let checkInSaving: { key: string; day: number } | null = null;
    // A submitted check-in shows on the dashboard and board before the server answers.
    let optimisticCheckIn: { participantId: string; challengeDay: number; date: string; values: Record<HabitKey, number> } | null = null;
    const checkInMoments = new Map<string, { kind: CheckInMoment; startedAt: number }>();
    let profilePictureDraft: ProfilePictureDraft | null = null;
    let profileTimeZoneDraft: ProfileTimeZoneDraft | null = null;
    const handledTimeZoneSuggestions = new Set<string>();
    const discussionReplyCache = new Map<string, DiscussionReplyCacheEntry>();
    const pendingDiscussionReplyPages = new WeakMap<HTMLButtonElement, Promise<boolean>>();
    const collapsedDiscussionThreads = new Set<string>();
    // Folding a whole conversation is independent of paging its earlier replies.
    let compactDiscussion = false;
    const discussionReplyVisibility = new Map<string, boolean>();
    const discussionDrafts = new Map<string, DiscussionDraft>();
    const discardedDiscussionDrafts = new Map<string, DiscussionDraft>();
    let discussionDraftOwner: string | null = null;
    let discussionDraftStorageFailed = false;
    let discussionSignInRecovery: { key: string; participantId: string } | null = null;
    let activeDiscussionDraft: { key: string; surface: string } | null = null;
    let discussionMutation: string | null = null;
    const PARTICIPANT_TABS: readonly ParticipantTab[] = ["checkin", "profile", "home"];
    const athleteSelectors = new Map<string, AthleteSelectorController>();
    let athleteDirectory: AthleteOption[] = [];
    let athleteDirectoryPromise: Promise<AthleteOption[]> | null = null;
    let athleteDirectoryState: "loading" | "ready" | "error" = "loading";
    let quoteAthleteResults: QuoteAthlete[] = [];
    let boardScrollObserver: ResizeObserver | null = null;
    let boardScrollObservedElement: Element | null = null;
    let mobileLeaderboardMedia: MediaQueryList | null = null;
    let mobileLeaderboardPage = 0;
    let discussionFeedOwner: string | null = null;
    const discussionFeedNotes = new Map<string, ParticipantNote>();
    const discussionFeedPending = new Set<string>();
    const discussionFeedUpdates = new Map<string, ParticipantNote>();
    const renderedDiscussionNotes = new WeakMap<HTMLElement, string>();
    let discussionFeedOrder: string[] = [];
    let discussionFeedVisible = DISCUSSION_BATCH_SIZE;
    let discussionFeedAutoBatches = 1;
    let discussionFeedRankedAt = Date.now();
    let discussionFeedBefore: DiscussionFeedCursor | null = null;
    let discussionFeedHasHistory = false;
    let discussionFeedLoading = false;
    let discussionFeedError = false;
    let discussionFeedGeneration = 0;
    let discussionFeedAcceptedGeneration = -1;
    let discussionFeedRefreshing = false;
    let watchDiscussionFeedEnd: ((enabled: boolean) => void) | undefined;
    let discussionFeedRestoredAnchor: { key: string; top: number } | null = null;
    let linkedDiscussionThread: ParticipantNote | null = null;
    let discussionNavigationGeneration = 0;
    let dashboardScrollObserver: ResizeObserver | null = null;
    let dashboardScrollObservedElement: Element | null = null;
    const autoScrollPositions = new WeakMap<Element, { left: number; manual: boolean }>();
    let dashboardHistoryExpanded = false;
    let participantActiveTab: ParticipantTab | null = null;
    let participantTabManual = false;
    let participantNotice: ParticipantNotice | null = null;
    let showInactiveLeaderboard = false;
    let restingBoardRows: DocumentFragment | null = null;
    let accessTab: AccessTab = "signup";
    let accessLoading = !!accessToken;
    let checkInDialogDismissed = false;
    let checkInDialogReturnFocus: HTMLElement | null = null;
    let checkInDialogHome: { parent: Node; nextSibling: ChildNode | null } | null = null;
    let checkInDialogInertStates: Array<{ element: HTMLElement; inert: boolean }> = [];
    let timeZoneCountryCodes: Map<string, string[]> | null = null;
    let preferredTimeZoneIds: Map<string, string> | null = null;
    let regionDisplayNames: Intl.DisplayNames | null = null;
    const timeZoneRenderKeys = new WeakMap<Element, string>();
    const timeZoneOffsetLabels = new Map<string, string>();
    let timeZoneOffsetMinute = -1;
    const quoteHistory = new Map<QuoteBucket, Set<number>>();
    let lastQuoteAthlete = safeStorageGet("lmxLastQuoteAthlete");
    let activeQuote: ChallengeQuote | null = null;
    let adviceStoryDraft: { id: string; body: string } | null = null;
    let adviceCheckInEditing: { participantId: string; adviceId: string; challengeDay: number } | null = null;
    let adviceStorySaving = false;


    function readSharedWindowApi(): SharedWindowApi {
        const api: SharedWindowApi = {};
        if ("PhenoAge" in window && isPhenoAgeApi(window.PhenoAge)) api.PhenoAge = window.PhenoAge;
        if ("BortzAge" in window && isBortzAgeApi(window.BortzAge)) api.BortzAge = window.BortzAge;
        if ("calculateAgeAtDate" in window && isAgeAtDateFunction(window.calculateAgeAtDate)) api.calculateAgeAtDate = window.calculateAgeAtDate;
        if ("getGeneration" in window && isGenerationFunction(window.getGeneration)) api.getGeneration = window.getGeneration;
        if ("slugifyName" in window && isSlugifyFunction(window.slugifyName)) api.slugifyName = window.slugifyName;
        return api;
    }

    function isPhenoAgeApi(value: unknown): value is PhenoAgeApi {
        return hasProperties(value, "calculatePhenoAge") && typeof value.calculatePhenoAge === "function";
    }

    function isBortzAgeApi(value: unknown): value is BortzAgeApi {
        return hasProperties(value, "calculateBortzAge") && typeof value.calculateBortzAge === "function";
    }

    function isAgeAtDateFunction(value: unknown): value is (birthDate: Date, atDate: Date) => number {
        return typeof value === "function";
    }

    function isGenerationFunction(value: unknown): value is (birthYear: number) => string {
        return typeof value === "function";
    }

    function isSlugifyFunction(value: unknown): value is (name: string, encode?: boolean) => string {
        return typeof value === "function";
    }

    function requiredElement<T extends HTMLElement>(id: string, expected: abstract new (...args: never[]) => T): T {
        const element = document.getElementById(id);
        if (!(element instanceof expected)) {
            throw new Error(`Required challenge element #${id} is missing or has the wrong type.`);
        }
        return element;
    }

    function optionalElement<T extends HTMLElement>(id: string, expected: abstract new (...args: never[]) => T): T | null {
        const element = document.getElementById(id);
        return element instanceof expected ? element : null;
    }

    function requiredInput(id: string): HTMLInputElement {
        return requiredElement(id, HTMLInputElement);
    }

    function optionalInput(id: string): HTMLInputElement | null {
        return optionalElement(id, HTMLInputElement);
    }

    function requiredSelect(id: string): HTMLSelectElement {
        return requiredElement(id, HTMLSelectElement);
    }

    function optionalSelect(id: string): HTMLSelectElement | null {
        return optionalElement(id, HTMLSelectElement);
    }

    function requiredForm(id: string): HTMLFormElement {
        return requiredElement(id, HTMLFormElement);
    }

    function requiredButton(id: string): HTMLButtonElement {
        return requiredElement(id, HTMLButtonElement);
    }

    function isHTMLElement(value: EventTarget | null): value is HTMLElement {
        return value instanceof HTMLElement;
    }

    function isButton(value: EventTarget | null): value is HTMLButtonElement {
        return value instanceof HTMLButtonElement;
    }

    function isParticipantTab(value: string | undefined): value is ParticipantTab {
        return value === "checkin" || value === "profile" || value === "home";
    }

    document.addEventListener("DOMContentLoaded", init);

    function revealActionCardFocus(card: HTMLElement): void {
        // Open pickers reveal their own selected option.
        const active = document.activeElement;
        if (!active || !card.contains(active) || !active.matches(":focus-visible")) return;
        if (active.closest("[data-timezone-picker].open") || active.hasAttribute("aria-activedescendant")) return;
        active.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
    }

    function fitActionCard(): void {
        const card = document.querySelector<HTMLElement>(".lmx-action-card");
        if (!card) return;
        const fit = () => {
            const root = getComputedStyle(document.documentElement);
            const header = parseFloat(root.getPropertyValue("--site-sticky-height")) || 52;
            const space = window.innerHeight - header - 1.5 * parseFloat(root.fontSize);
            // When a tall form is sticky the browser can scroll the page
            // without ever bringing its last fields into view.
            card.classList.toggle("lmx-action-card-tall", card.offsetHeight > space);
        };
        const observer = new ResizeObserver(fit);
        observer.observe(card);
        const header = document.getElementById("site-sticky-header");
        if (header) observer.observe(header);
        window.addEventListener("resize", () => {
            fit();
            const composer = document.activeElement?.closest<HTMLElement>("[data-discussion-draft]");
            revealActionCardFocus(composer || card);
        });
        fit();
    }

    async function init() {
        fitActionCard();
        fillTimeZones(requiredSelect("lmxSignupTimeZone"));
        fillTimeZones(requiredSelect("lmxEditTimeZone"));
        initSuggestionPickers();
        renderQuestionPreview();
        wireForms();
        wireLeaderboardPager();
        wireBoardLanes();
        wireBoardDayCursor();
        wireDiscussionFeed();
        wireDiscussionNavigation();
        wireAccessTabs();
        initAthleteSelectors();
        wireIdentityControls();
        wireNotePhotoViewer();
        wireDiscussionRecovery();
        wireCheckInDialog();
        if (accessLoading) renderAccessLoading();

        try {
            await consumeUrlTokens();
            await refreshState();
            scrollBoardToLatestDay();
            await navigateDiscussion(window.location.hash, undefined, true);
        } catch (err) {
            const statusId = accessTab === "signin" ? "lmxResendStatus" : "lmxSignupStatus";
            setStatus(statusId, messageOf(err), true);
            if (!publicState) {
                try {
                    await refreshPublicOnly();
                } catch (fallbackError) {
                    setStatus(statusId, messageOf(fallbackError), true);
                }
            }
        } finally {
            const page = document.querySelector<HTMLElement>(".lmx-page");
            if (page?.getAttribute("aria-busy") === "true") {
                accessLoading = false;
                renderPanels(publicState || {});
                page.setAttribute("aria-busy", "false");
            }
        }
    }

    function wireForms() {
        document.addEventListener("pointerdown", () => { pointerGesture = true; }, true);
        // A touch compatibility click can arrive after pointerup. Its target is fixed at click dispatch.
        document.addEventListener("click", finishPointerGesture, true);
        document.addEventListener("pointercancel", finishPointerGesture, true);
        document.addEventListener("keydown", finishPointerGesture, true);
        window.addEventListener("blur", finishPointerGesture);
        const signupForm = requiredForm("lmxSignupForm");
        const editForm = requiredForm("lmxEditForm");
        const signupAgain = requiredButton("lmxSignupAgain");
        const signupEmailInput = requiredInput("lmxSignupEmail");
        const profilePictureInput = requiredInput("lmxProfilePictureInput");
        const profilePictureButton = requiredButton("lmxProfilePictureButton");
        const editTimeZone = requiredSelect("lmxEditTimeZone");
        const inactiveToggle = optionalElement("lmxInactiveToggle", HTMLButtonElement);
        wireEmailValidityReset(signupEmailInput);
        // The completion rail is silent and uses the same normalization as submission.
        // These text inputs deliberately accept copied email formats before validation.
        const refreshSignupCompletion = () => {
            const email = normalizeEmailValue(signupEmailInput.value);
            signupEmailInput.dataset.complete = String(!!email && isEmailAddress(email));
            const name = requiredInput("lmxSignupName");
            name.setCustomValidity(!name.disabled && /[^\s<>@]+@[^\s<>@]+\.[^\s<>@]+/.test(name.value)
                ? "Choose a public username without an email address." : "");
            name.dataset.complete = String(!!name.value.trim() && name.validity.valid);
        };
        signupForm.addEventListener("input", refreshSignupCompletion);
        signupForm.addEventListener("change", refreshSignupCompletion);
        signupForm.addEventListener("reset", () => queueMicrotask(refreshSignupCompletion));
        refreshSignupCompletion();
        wireSignInForm();

        // The selector displays a name, but the chosen profile is identified by its slug.
        const signupDraft = () => JSON.stringify([...new FormData(signupForm), requiredInput("lmxSignupAthlete").dataset.athleteSlug]);
        signupForm.addEventListener("submit", async event => {
            event.preventDefault();
            accessTab = "signup";
            const signupEmail = validateEmailInput(signupEmailInput);
            if (!signupEmail) return;

            await withButton(signupForm.querySelector("button[type='submit']"), async () => {
                const payload = {
                    email: signupEmail,
                    displayName: getIdentityDisplayName("signup"),
                    timeZoneId: requiredSelect("lmxSignupTimeZone").value,
                    athleteLink: getIdentityAthletePayload("signup")
                };
                const submitted = signupDraft();
                setStatus("lmxSignupStatus", "", false);
                await postJson(`${API}/signup`, payload);
                window.LwcSiteStats?.trackGoogleKeyEvent?.("challenge_signup_succeeded");
                if (signupDraft() !== submitted) {
                    setStatus("lmxSignupStatus", `Check ${signupEmail} for the link. Your changes haven’t been sent.`, false);
                    return;
                }
                // Edit signup reopens this form, including the selected athlete and timezone.
                signupSubmitted = true;
                renderAll();
                window.LwcCelebrate?.play(document.querySelector("#lmxSignupDonePanel .lmx-card-head"), { level: "rise", tone: "success", delay: 120 });
            }, "Joining...");
        });

        signupAgain.addEventListener("click", () => {
            accessTab = "signup";
            signupSubmitted = false;
            setStatus("lmxSignupStatus", "", false);
            renderAll();
        });

        document.querySelectorAll<HTMLButtonElement>("[data-lmx-tab]").forEach(button => {
            button.addEventListener("click", () => {
                if (button.disabled || button.getAttribute("aria-disabled") === "true") return;
                setParticipantTab(button.dataset.lmxTab, true);
            });
            button.addEventListener("keydown", event => {
                handleParticipantTabKeydown(event, button);
            });
        });

        window.addEventListener("beforeunload", event => {
            if (!adviceStoryDraft?.body && !checkInDrafts.size && !pendingNotePhotos.size && !hasUnpublishedDiscussionWork()
                && !hasProfileTimeZoneChanges() && !profileTimeZoneDraft?.saving) return;
            event.preventDefault();
            event.returnValue = "";
        });

        profilePictureButton.addEventListener("click", () => {
            if (profilePictureDraft?.uploading) return;
            if (profilePictureDraft) void uploadProfilePicture(profilePictureDraft.file, profilePictureInput);
            else profilePictureInput.click();
        });
        requiredButton("lmxChooseProfilePictureButton").addEventListener("click", () => {
            if (!profilePictureDraft?.uploading) profilePictureInput.click();
        });

        profilePictureInput.addEventListener("change", async () => {
            const file = profilePictureInput.files && profilePictureInput.files[0];
            if (file) await uploadProfilePicture(file, profilePictureInput);
        });

        editForm.addEventListener("submit", async event => {
            event.preventDefault();
            await saveProfileTimeZone();
        });

        requiredButton("lmxReviewTimeZoneButton").addEventListener("click", () => handleTimeZoneSuggestion(true));
        requiredButton("lmxKeepTimeZoneButton").addEventListener("click", () => handleTimeZoneSuggestion(false));
        window.addEventListener("focus", renderTimeZoneSuggestion);
        document.addEventListener("visibilitychange", () => {
            if (document.visibilityState === "visible") renderTimeZoneSuggestion();
        });
        window.addEventListener("storage", event => {
            if (event.key?.startsWith("lmxTimeZoneChoice:")) renderTimeZoneSuggestion();
        });

        inactiveToggle?.addEventListener("click", () => {
            showInactiveLeaderboard = !showInactiveLeaderboard;
            const state = displayedState();
            if (state) toggleRestingRows(state);
        });

        editTimeZone.addEventListener("change", () => {
            if (profileTimeZoneDraft) {
                profileTimeZoneDraft.timeZoneId = editTimeZone.value;
                profileTimeZoneDraft.error = "";
                renderProfileTimeZoneControls();
            }
        });
    }

    function wireLeaderboardPager(): void {
        const olderButton = optionalElement("lmxWeekOlder", HTMLButtonElement);
        const newerButton = optionalElement("lmxWeekNewer", HTMLButtonElement);

        olderButton?.addEventListener("click", () => changeLeaderboardPage(1));
        newerButton?.addEventListener("click", () => changeLeaderboardPage(-1));

        mobileLeaderboardMedia = window.matchMedia(MOBILE_LEADERBOARD_QUERY);
        mobileLeaderboardMedia.addEventListener("change", () => {
            mobileLeaderboardPage = 0;
            // The browser restores the wide board's old scroll position, cut to the phone's fortnight; start at the latest day.
            const scroller = document.querySelector("#lmxBoardSection .lmx-board-scroll");
            if (scroller) autoScrollPositions.delete(scroller);
            const focused = document.activeElement;
            const pager = document.getElementById("lmxWeekPager");
            const state = displayedState();
            if (state) renderBoard(state, "resize");
            if (focused === scroller && pager && !pager.hidden) {
                pager.querySelector<HTMLButtonElement>("button:enabled")?.focus();
            } else if (pager?.contains(focused) && scroller instanceof HTMLElement) {
                scroller.focus({ preventScroll: true });
                scroller.scrollIntoView({ block: "start", behavior: "instant" });
            }
        });
    }

    function changeLeaderboardPage(delta: number): void {
        const state = displayedState();
        if (!state) return;

        const dayWindow = leaderboardDayWindow(state);
        mobileLeaderboardPage = Math.max(0, Math.min(dayWindow.pageCount - 1, dayWindow.pageIndex + delta));
        if (mobileLeaderboardPage === dayWindow.pageIndex) return;
        renderBoard(state, delta > 0 ? "older" : "newer");
    }

    /** The habit key shows one habit's string on its own across the board; the same key shows all four again. */
    function wireBoardLanes(): void {
        const board = document.getElementById("lmxBoard");
        const keys = Array.from(document.querySelectorAll<HTMLButtonElement>("#lmxBoardSection .lmx-habit-key button[data-key]"));
        if (!board || !keys.length) return;
        keys.forEach(key => key.addEventListener("click", () => {
            const lane = board.dataset.lane === key.dataset.key ? "" : key.dataset.key || "";
            if (lane) board.dataset.lane = lane; else delete board.dataset.lane;
            keys.forEach(other => {
                const pressed = String(other.dataset.key === lane);
                if (other.getAttribute("aria-pressed") !== pressed) other.setAttribute("aria-pressed", pressed);
            });
        }));
    }

    /** A board without check-ins keeps the key as a plain legend. */
    function setBoardKeysEnabled(enabled: boolean): void {
        document.querySelectorAll<HTMLButtonElement>("#lmxBoardSection .lmx-habit-key button").forEach(key => { key.disabled = !enabled; });
    }

    /** On a wide board one highlight follows the pointer from day to day, through every row. */
    function wireBoardDayCursor(): void {
        const board = document.getElementById("lmxBoard");
        if (!board || !window.matchMedia("(hover: hover) and (pointer: fine)").matches) return;
        let active: HTMLElement | null = null;
        let day = "";
        let frame = 0;
        const show = (next: string) => {
            if (day === next && (active?.isConnected || !next)) return;
            day = next;
            if (frame) return;
            frame = requestAnimationFrame(() => {
                frame = 0;
                const cursor = document.getElementById("lmxDayCursor");
                if (!cursor) return;
                const header = board.firstElementChild?.querySelector(".lmx-header-days");
                const column = day && header ? header.querySelector<HTMLElement>(`[data-column="${CSS.escape(day)}"]`) : null;
                if (column === active) return;
                active?.classList.remove("is-cursor");
                active = column;
                if (column && header) {
                    cursor.style.setProperty("--lmx-cursor-column", String(Array.prototype.indexOf.call(header.children, column)));
                    column.classList.add("is-cursor");
                }
                cursor.classList.toggle("is-on", !!column);
            });
        };
        board.addEventListener("pointerover", event => {
            if (event.pointerType === "touch" || mobileLeaderboardMedia?.matches) return;
            const target = event.target instanceof Element ? event.target.closest<HTMLElement>(".lmx-cell:is([data-day], [data-column])") : null;
            show(target?.dataset.day || target?.dataset.column || "");
        });
        board.addEventListener("pointerleave", () => show(""));
    }

    function syncDiscussionReplyActionOrder(): void {
        const belowContent = window.matchMedia(MOBILE_DISCUSSION_ACTIONS_QUERY).matches;
        document.querySelectorAll<HTMLElement>("[data-discussion-reply-id]").forEach(reply => {
            const actions = reply.querySelector<HTMLElement>(".lmx-discussion-reply-footer");
            const meta = reply.querySelector<HTMLElement>(":scope > .lmx-discussion-reply-meta");
            const editor = reply.querySelector<HTMLElement>(":scope > [data-discussion-reply-editor-slot]");
            if (!actions || actions.children.length < 2 || !meta || !editor) return;
            const parent = belowContent ? reply : meta;
            if (actions.parentElement === parent) return;
            const focused = document.activeElement;
            const feedback = reply.querySelector<HTMLElement>(":scope > .lmx-discussion-copy-feedback");
            const feedbackFocused = !!feedback && focused instanceof HTMLElement && feedback.contains(focused);
            const restoreFocus = focused instanceof HTMLElement && (actions.contains(focused) || feedbackFocused);
            parent.insertBefore(actions, belowContent ? editor : null);
            if (feedback) placeDiscussionCopyFeedback(reply, feedback);
            if (restoreFocus) focused.focus({ preventScroll: !feedbackFocused });
        });
    }

    // Search results are a separate view. Keep the original feed, editors and pagination intact.
    let searchThread: string | null = null;
    let selectedMatch: HTMLAnchorElement | null = null;
    let selectedMatchTop = 0;
    let searchVersion = 0;
    let searchTimer = 0;

    function wireDiscussionSearch(): void {
        const input = requiredInput("lmxFind");
        const browse = document.getElementById("lmxDiscussionBrowse")!;
        const filters = browse.querySelectorAll<HTMLButtonElement>("[data-find]");
        const results = document.getElementById("lmxFindMatches")!;
        const clear = requiredButton("lmxFindClear");
        const more = requiredButton("lmxFindMore");
        const refresh = (delay = 0) => {
            window.clearTimeout(searchTimer);
            const version = ++searchVersion;
            const query = input.value.trim();
            const filter = browse.querySelector<HTMLElement>("[data-find][aria-pressed=true]")!.dataset.find!;
            clear.hidden = !input.value;
            selectedMatch = null;
            const active = !!query || filter !== "all";
            document.getElementById("lmxSearchResults")!.hidden = !active;
            document.getElementById("lmxFindStatus")!.textContent = active ? "Searching…" : "";
            results.replaceChildren();
            more.hidden = true;
            if (active) searchTimer = window.setTimeout(() => void loadMatches(0), delay);
            else {
                // A result can be much older than the current feed page.
                renderNotes(currentDiscussionNotes(), !!participantState);
                window.LwcLmxDiscussion?.measure();
            }

            async function loadMatches(offset: number): Promise<void> {
                const status = document.getElementById("lmxFindStatus")!;
                more.setAttribute("aria-disabled", "true");
                more.onclick = null;
                results.setAttribute("aria-busy", "true");
                try {
                    const page = await postJson(`${API}/discussion/search`, {
                        accessToken: participantState ? accessToken : null, query, filter, offset
                    });
                    if (version !== searchVersion) return;
                    const first = results.lastElementChild;
                    results.insertAdjacentHTML("beforeend", page.results.map(hit => discussionMatchHtml(hit, query)).join(""));
                    if (offset && document.activeElement === more) (first?.nextElementSibling as HTMLElement)?.focus();
                    status.textContent = page.total ? `${page.total} ${page.total === 1 ? "thread" : "threads"}` :
                        !query && filter === "unread" ? "You’re caught up" : "No matching discussions";
                    const next = offset + page.results.length;
                    more.hidden = !page.results.length || next >= page.total;
                    more.textContent = "More results";
                    more.onclick = () => void loadMatches(next);
                } catch {
                    if (version !== searchVersion) return;
                    status.textContent = "Couldn’t search discussions.";
                    more.hidden = false;
                    more.textContent = "Retry";
                    more.onclick = () => void loadMatches(offset);
                } finally {
                    if (version === searchVersion) {
                        results.removeAttribute("aria-busy");
                        more.removeAttribute("aria-disabled");
                    }
                }
            }
        };
        input.addEventListener("input", event => {
            if (!(event as InputEvent).isComposing) refresh(250);
        });
        input.addEventListener("compositionend", () => refresh(250));
        input.addEventListener("keydown", event => {
            if (event.isComposing) return;
            if (event.key === "Enter" || event.key === "ArrowDown") {
                event.preventDefault();
                const first = results.querySelector("a");
                if (first) first.focus();
                else if (event.key === "Enter") refresh();
            } else if (event.key === "Escape") {
                event.preventDefault();
                clear.click();
            }
        });
        filters.forEach(filter => filter.addEventListener("click", () => {
            filters.forEach(button => button.setAttribute("aria-pressed", String(button === filter)));
            refresh();
        }));
        clear.addEventListener("click", () => { input.value = ""; refresh(); input.focus(); });
        requiredButton("lmxFindReset").addEventListener("click", () => {
            input.value = "";
            filters[0]!.click();
            // Go back to reading without bringing up the phone keyboard again.
            filters[0]!.focus({ preventScroll: true });
        });
        results.addEventListener("click", event => {
            const link = event.target instanceof Element ? event.target.closest("a") : null;
            if (!link || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            selectedMatch = link;
            selectedMatchTop = link.getBoundingClientRect().top;
            if (location.hash !== "#discussion") history.pushState({}, "", "/longevitymaxxing#discussion");
            openDiscussionLink(link.href, undefined, true);
        });
        requiredButton("lmxSearchBack").addEventListener("click", () => history.back());
    }

    function syncDiscussionSearchOwner(): void {
        ++searchVersion;
        window.clearTimeout(searchTimer);
        selectedMatch = null;
        setSearchThread(null);
        requiredInput("lmxFind").value = "";
        requiredButton("lmxFindClear").hidden = true;
        document.getElementById("lmxSearchResults")!.hidden = true;
        document.getElementById("lmxFindMatches")!.replaceChildren();
        document.querySelectorAll<HTMLButtonElement>("#lmxDiscussionBrowse [data-find]").forEach(button => {
            button.setAttribute("aria-pressed", String(button.dataset.find === "all"));
            button.hidden = !participantState && (button.dataset.find === "mine" || button.dataset.find === "unread");
        });
    }

    function setSearchThread(key: string | null): void {
        searchThread = key;
        document.getElementById("lmxNotesPanel")!.classList.toggle("lmx-search-thread", !!key);
        requiredButton("lmxSearchBack").hidden = !key;
        document.querySelectorAll<HTMLElement>("#lmxNotes > article").forEach(article =>
            article.classList.toggle("lmx-match", article.dataset.feedKey === key));
    }

    const discussionAnnouncementIcon = '<span class="lmx-discussion-author-avatar lmx-announcement-icon"><i class="fas fa-bullhorn" aria-hidden="true"></i></span>';

    function discussionMatchHtml(hit: DiscussionSearchHit, query: string): string {
        const { thread, replyId, replyAuthor, displayName } = hit;
        const url = discussionPermalink(thread) + (replyId ? `/reply/${encodeURIComponent(replyId)}` : "");
        const row = challengeParticipants().find(row => row.participantId === thread.participantId) || null;
        const matches = discussionWordMatcher(query);
        const highlight = (text: string) => text.split(/([\p{L}\p{M}\p{N}]+)/u).map(part =>
            matches(part) ? `<mark>${esc(part)}</mark>` : esc(part)).join("");
        const count = hit.replyCount;
        return `<a class="lmx-find-match" href="${escAttr(url)}" data-thread="${escAttr(discussionPermalink(thread))}"${hit.inRemarks ? " data-in-remarks" : ""}>
            ${hit.isAnnouncement ? discussionAnnouncementIcon : discussionAvatarHtml(thread.participantId, displayName, row)}
            <span class="lmx-match-content">
                <span class="lmx-match-title"><strong>${highlight(displayName)}</strong>
                    ${thread.challengeDay ? `<span class="lmx-day-chip">Day ${thread.challengeDay}</span>` : ""}
                    ${hit.needsAdvice ? '<span class="lmx-advice-badge">Needs advice</span>' : ""}
                    ${hit.isUnread ? '<span class="lmx-unread-marker" role="img" aria-label="Unread"></span>' : ""}
                </span>
                <span class="lmx-match-text">${replyAuthor ? `<b>${highlight(replyAuthor)}</b> · ` : ""}${highlight(hit.excerpt || (replyId ? "Photo reply" : "Photo"))}</span>
                <span class="lmx-match-activity">${esc(formatDiscussionTime(hit.lastActivityAtUtc))}${count ? ` · ${count} ${count === 1 ? "reply" : "replies"}` : ""}</span>
            </span>
            <i class="fas fa-chevron-right" aria-hidden="true"></i>
        </a>`;
    }

    function discussionWordMatcher(query: string): (word: string) => boolean {
        const fold = (text: string) => text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();
        const terms = fold(query).match(/[\p{L}\p{N}]+/gu) || [];
        return word => terms.some(term => fold(word).includes(term));
    }

    // Highlight text ranges without rewriting links, mentions or an open editor.
    function highlightDiscussionMatch(target: HTMLElement): void {
        if (!("highlights" in CSS) || !("Highlight" in window)) return;
        const query = requiredInput("lmxFind").value.trim();
        if (!query) return;
        const matches = discussionWordMatcher(query);
        const highlight = new Highlight();
        const body = target.matches("article") ? ":scope > p, .lmx-advice-story > p, .lmx-advice-context > p, .lmx-announcement-content p"
            : "[data-discussion-reply-body]";
        target.querySelectorAll(body).forEach(element => {
            const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
            for (let node = walker.nextNode(); node; node = walker.nextNode()) {
                for (const match of node.textContent!.matchAll(/[\p{L}\p{M}\p{N}]+/gu)) {
                    if (!matches(match[0])) continue;
                    const range = new Range();
                    range.setStart(node, match.index);
                    range.setEnd(node, match.index + match[0].length);
                    highlight.add(range);
                }
            }
        });
        CSS.highlights.set("lmx-match", highlight);
    }

    function wireDiscussionFeed(): void {
        wireDiscussionSearch();
        wireDiscussionHoverRead();
        window.matchMedia(MOBILE_DISCUSSION_ACTIONS_QUERY).addEventListener("change", syncDiscussionReplyActionOrder);
        requiredButton("lmxFeedCompact").addEventListener("click", () => {
            compactDiscussion = !compactDiscussion;
            discussionReplyVisibility.clear();
            updateDiscussionDensity();
            document.querySelectorAll<HTMLElement>("#lmxNotes > article").forEach(updateDiscussionFold);
        });
        requiredButton("lmxFeedOlder").addEventListener("click", () => void loadDiscussionFeed(true));
        requiredButton("lmxFeedNew").addEventListener("click", showNewDiscussionPosts);
        const sentinel = document.getElementById("lmxFeedSentinel");
        if (sentinel && typeof IntersectionObserver === "function") {
            // Closing a modal need not move the sentinel. Ask for a fresh
            // intersection so scrolling away during the alert cancels the load.
            const resume = new MutationObserver(() => watchDiscussionFeedEnd?.(true));
            const end = new IntersectionObserver(entries => {
                resume.disconnect();
                if (!entries.at(-1)?.isIntersecting || discussionFeedAutoBatches >= DISCUSSION_AUTO_BATCHES ||
                    discussionFeedLoading || discussionFeedError) return;
                const modal = Array.from(document.querySelectorAll("[aria-modal='true']")).find(dialog => dialog.getClientRects().length);
                if (modal) resume.observe(modal, { attributeFilter: ["hidden", "open", "aria-modal", "class", "style"] });
                else void loadDiscussionFeed(false);
            }, { rootMargin: "0px 0px 200px 0px" });
            watchDiscussionFeedEnd = enabled => {
                resume.disconnect();
                end.disconnect();
                end.takeRecords();
                if (enabled) end.observe(sentinel);
            };
        }
        window.addEventListener("pagehide", saveDiscussionFeedPosition);
        window.setInterval(() => {
            if (!document.hidden && document.getElementById("lmxNotesPanel")?.getClientRects().length &&
                !discussionMutation && !discussionFeedLoading)
                void refreshDiscussionFeed();
        }, 60_000);
    }

    function showNewDiscussionPosts(): void {
        const visible = new Set(discussionFeedOrder.slice(0, discussionFeedVisible));
        const previousNotes = new Map(discussionFeedOrder.filter(key => discussionFeedPending.has(key))
            .map(key => [key, discussionFeedNotes.get(key)!]));
        discussionReadHolds.clear();
        discussionFeedUpdates.forEach((note, key) => discussionFeedNotes.set(key, note));
        discussionFeedUpdates.clear();
        discussionFeedOrder = discussionThreadsInHotOrder(Array.from(discussionFeedNotes.values()), false).map(discussionPermalink);

        const pendingKeys = discussionFeedOrder.filter(key => discussionFeedPending.has(key));
        const targetKey = pendingKeys.find(key => !previousNotes.has(key)) ?? pendingKeys[0];
        discussionFeedOrder.forEach((key, index) => {
            if (visible.has(key) || discussionFeedPending.has(key))
                discussionFeedVisible = Math.max(discussionFeedVisible, index + 1);
        });
        discussionFeedPending.clear();
        renderNotes(currentDiscussionNotes(), !!participantState);
        if (!targetKey) return;

        const note = discussionFeedNotes.get(targetKey)!;
        const previous = previousNotes.get(targetKey);
        let href = targetKey;
        if (previous) {
            const previousReplyIds = new Set((previous.advice?.replies ?? previous.replies)?.map(reply => reply.id));
            const newReply = (note.advice?.replies ?? note.replies)?.find(reply =>
                !previousReplyIds.has(reply.id) && Date.parse(reply.createdAtUtc) >= discussionActivityTimestamp(previous));
            href = newReply ? `${targetKey}/reply/${encodeURIComponent(newReply.id)}` : discussionUnreadLink(note)?.href ?? targetKey;
        }
        const article = document.querySelector<HTMLElement>(`#lmxNotes > article[data-feed-key="${CSS.escape(targetKey)}"]`);
        if (article) openDiscussionLink(href, article, false);
    }

    async function refreshDiscussionFeed(): Promise<void> {
        if (discussionFeedRefreshing) return;
        discussionFeedRefreshing = true;
        const generation = discussionFeedGeneration;
        const acceptedGeneration = stateAcceptanceGeneration;
        const token = accessToken;
        try {
            const state = token ? await postJson(`${API}/participant`, { token }) : null;
            const board = state?.public ?? await getJson(`${API}/state`);
            const notes = state ? participantDiscussionThreads(state) : publicDiscussionThreads(board);
            const readContexts: DiscussionReadContext[] = state?.readContext ? [state.readContext] : [];
            const unavailable: ParticipantNote[] = [];
            // A newly answered or edited old request may fall outside the bounded state window.
            const returned = new Set(notes.map(discussionPermalink));
            const removed = removedDiscussionAuthor(board);
            const missing: ParticipantNote[] = [];
            const cached = new Map([...discussionFeedNotes, ...discussionFeedUpdates]);
            for (const [key, note] of cached) {
                if (returned.has(key)) continue;
                if (removed(note)) unavailable.push(note);
                else if (discussionNeedsAdvice(note) || discussionUnreadPriority(note)) missing.push(note);
            }
            for (let start = 0; start < missing.length; start += 4) {
                await Promise.all(missing.slice(start, start + 4).map(async note => {
                    try {
                        const thread = await lookupDiscussionThread(note);
                        if (thread.note) notes.push(thread.note);
                        else if (thread.systemPost) notes.push(systemDiscussionThread(thread.systemPost));
                        if (thread.readContext) readContexts.push(thread.readContext);
                    } catch (error) {
                        if (hasProperties(error, "status") && error.status === 404) unavailable.push(note);
                        // Transient failures keep the last known request until a later refresh.
                    }
                }));
            }
            await window.LwcTouch?.waitForPress?.();
            // A reply or check-in accepted while this request was pending is newer than its snapshot.
            if (generation !== discussionFeedGeneration || acceptedGeneration !== stateAcceptanceGeneration ||
                token !== accessToken || discussionMutation) return;
            const removedReplies = pruneRemovedDiscussionReplies(removed);
            const priorities = new Map(Array.from(discussionFeedNotes, ([key, note]) => [key, discussionUnreadPriority(note)]));
            if (!hasUnpublishedDiscussionWork()) discussionReadHolds.clear();
            readContexts.forEach(acceptDiscussionReadContext);
            for (const note of unavailable) {
                const key = discussionPermalink(note);
                const previous = discussionUnread.get(key);
                if (previous) discussionUnread.set(key, { ...previous, unreadCount: 0, notifications: [], firstUnreadReplyId: null, hasOpeningMention: false });
                discussionThreadReadRevisions.set(key, discussionReadRevision);
                discussionReadHolds.delete(key);
                unavailableDiscussionThreads.add(key);
                discussionFeedPending.delete(key); discussionFeedUpdates.delete(key);
                const drafts = Array.from(discussionDrafts.values()).filter(draft => isDiscussionDraftThread(note, draft) && discussionDraftHasChanges(draft));
                const editor = discussionPostEditors.get(key);
                const storyEditor = adviceStoryEditors.get(key);
                if (editor || storyEditor || drafts.length) {
                    const message = "This discussion is no longer available. Your draft is kept.";
                    drafts.forEach(draft => { draft.error = message; });
                    storyEditor?.refresh();
                    if (editor) {
                        editor.querySelector<HTMLButtonElement>("[type=submit]")!.disabled = true;
                        editor.querySelector<HTMLElement>(".lmx-status")!.textContent = message;
                    }
                } else forgetDiscussionPost(key);
            }
            updateDiscussionUnreadCues();
            if (unavailable.length && !discussionFeedOrder.length) {
                for (const note of discussionThreadsInHotOrder(notes)) {
                    const key = discussionPermalink(note);
                    discussionFeedNotes.set(key, note); discussionFeedOrder.push(key);
                }
                if (state?.discussionSnapshot) {
                    discussionFeedBefore = state.discussionSnapshot.nextCursor;
                    discussionFeedHasHistory = !!discussionFeedBefore;
                }
            }
            const atTop = (document.getElementById("lmxNotes")?.getBoundingClientRect().top || 0) >= -80;
            const reorderNow = atTop && !hasUnpublishedDiscussionWork();
            let reorder = false;
            for (const note of notes) {
                const key = discussionPermalink(note);
                const before = priorities.get(key) || 0;
                const priority = discussionUnreadPriority(note);
                if (before === priority) continue;
                if (reorderNow && (priority || discussionFeedOrder.includes(key))) {
                    discussionFeedNotes.set(key, note);
                    discussionFeedUpdates.delete(key);
                    discussionFeedPending.delete(key);
                    reorder = true;
                } else if (priority > before) {
                    discussionFeedUpdates.set(key, note);
                    discussionFeedPending.add(key);
                } else if (discussionFeedUpdates.has(key) && JSON.stringify(discussionFeedNotes.get(key)) === JSON.stringify(note)) {
                    // A read receipt can withdraw a notification without changing the post.
                    discussionFeedUpdates.delete(key);
                    discussionFeedPending.delete(key);
                }
            }
            if (reorder) reconcileAdviceFeedOrder();
            if (queueDiscussionFeedUpdates(notes) || unavailable.length || removedReplies || reorder) renderNotes(currentDiscussionNotes(), !!participantState);
            else updateDiscussionFeedControls();
        } catch { /* A background refresh must not interrupt reading or drafts. */ }
        finally { discussionFeedRefreshing = false; }
    }

    function queueDiscussionFeedUpdates(notes: ParticipantNote[]): boolean {
        let adviceUpdated = false;
        let advicePriorityChanged = false;
        for (const note of discussionThreadsInHotOrder(notes, false)) {
            const key = discussionPermalink(note);
            const previous = discussionFeedUpdates.get(key) || discussionFeedNotes.get(key);
            if (isOlderAdviceThread(note, previous)) continue;
            if (JSON.stringify(previous) === JSON.stringify(note)) continue;
            if (discussionNeedsAdvice(note) || previous && discussionNeedsAdvice(previous)) {
                advicePriorityChanged ||= !previous || discussionNeedsAdvice(previous) !== discussionNeedsAdvice(note);
                discussionFeedNotes.set(key, note);
                discussionFeedUpdates.delete(key);
                discussionFeedPending.delete(key);
                adviceUpdated = true;
                continue;
            }
            discussionFeedUpdates.set(key, note);
            discussionFeedPending.add(key);
        }
        if (advicePriorityChanged) reconcileAdviceFeedOrder();
        return adviceUpdated;
    }

    function reconcileAdviceFeedOrder(): void {
        const visible = new Set(discussionFeedOrder.slice(0, discussionFeedVisible));
        const included = new Set(discussionFeedOrder);
        discussionFeedOrder = discussionThreadsInHotOrder(Array.from(discussionFeedNotes.values())
            .filter(note => included.has(discussionPermalink(note)) || discussionNeedsAdvice(note) || discussionUnreadPriority(note)), false)
            .map(discussionPermalink);
        discussionFeedOrder.forEach((key, index) => {
            if (visible.has(key)) discussionFeedVisible = Math.max(discussionFeedVisible, index + 1);
        });
    }

    function isOlderAdviceThread(note: ParticipantNote, previous: ParticipantNote | undefined): boolean {
        return (note.advice?.version || 0) < (previous?.advice?.version || 0);
    }

    function currentDiscussionNotes(): ParticipantNote[] {
        return participantState ? participantDiscussionThreads(participantState)
            : publicState ? publicDiscussionThreads(publicState) : [];
    }

    function discussionFeedPosition(note: ParticipantNote): DiscussionFeedCursor {
        return {
            rankedAtUnixMs: discussionFeedRankedAt,
            score: Math.round(discussionHotScore(note, discussionFeedRankedAt) * 1e9) / 1e9,
            activityAtUnixMs: discussionActivityTimestamp(note),
            challengeDay: note.challengeDay,
            participantId: note.participantId,
            systemPostId: note.systemPostId || null,
            needsAdvice: discussionNeedsAdvice(note)
        };
    }

    function syncDiscussionFeed(notes: ParticipantNote[]): void {
        const owner = participantState?.participant.id || "public";
        if (discussionFeedOwner !== owner) {
            if (discussionFeedOwner !== null) linkedDiscussionThread = null;
            discussionFeedOwner = owner;
            syncDiscussionSearchOwner();
            for (const form of discussionPostEditors.values()) clearPendingNotePhotos(checkInDayKey(form));
            discussionPostEditors.clear();
            adviceStoryEditors.clear();
            discussionFeedGeneration++;
            discussionFeedNotes.clear();
            discussionFeedOrder = [];
            discussionFeedPending.clear();
            discussionFeedUpdates.clear();
            compactDiscussion = false;
            discussionReplyVisibility.clear();
            collapsedDiscussionThreads.clear();
            discussionFeedAcceptedGeneration = -1;
            discussionFeedVisible = DISCUSSION_BATCH_SIZE;
            discussionFeedAutoBatches = 1;
            discussionFeedRankedAt = Date.now();
            discussionFeedBefore = null;
            discussionFeedHasHistory = false;
            discussionFeedLoading = false;
            discussionFeedError = false;
            restoreDiscussionFeedPosition(owner);
            updateDiscussionDensity();
            if (discussionFeedOrder.length) {
                const snapshot = participantState?.discussionSnapshot || publicState?.discussionSnapshot;
                if (snapshot) {
                    for (const note of notes) {
                        const key = discussionPermalink(note);
                        discussionFeedNotes.set(key, note);
                        discussionFeedUpdates.delete(key);
                        discussionFeedPending.delete(key);
                    }
                    const first = snapshot.keys.map(discussionPermalink).filter(key => discussionFeedNotes.has(key));
                    const initial = new Set(first);
                    discussionFeedOrder = first.concat(discussionFeedOrder.filter(key => !initial.has(key)));
                    discussionFeedBefore = snapshot.nextCursor;
                    discussionFeedHasHistory = !!snapshot.nextCursor;
                } else queueDiscussionFeedUpdates(notes);
                discussionFeedAcceptedGeneration = stateAcceptanceGeneration;
            }
        }
        if (discussionFeedAcceptedGeneration !== stateAcceptanceGeneration) {
            discussionFeedAcceptedGeneration = stateAcceptanceGeneration;
            const ordered = discussionThreadsInHotOrder(notes);
            if (!discussionFeedOrder.length) {
                for (const note of ordered) {
                    const key = discussionPermalink(note);
                    discussionFeedNotes.set(key, note);
                    discussionFeedOrder.push(key);
                }
                const snapshot = participantState?.discussionSnapshot || publicState?.discussionSnapshot;
                if (snapshot) {
                    const keys = snapshot.keys.map(discussionPermalink);
                    discussionFeedOrder = keys.filter(key => discussionFeedNotes.has(key));
                    discussionFeedBefore = snapshot.nextCursor;
                    discussionFeedHasHistory = !!snapshot.nextCursor;
                } else {
                    const last = ordered.at(-1);
                    discussionFeedBefore = last ? discussionFeedPosition(last) : null;
                    discussionFeedHasHistory = ordered.length >= DISCUSSION_THREAD_LIMIT;
                }
            } else {
                const visible = new Set(discussionFeedOrder.slice(0, discussionFeedVisible));
                let advicePriorityChanged = false;
                for (const note of ordered) {
                    const key = discussionPermalink(note);
                    const previous = discussionFeedNotes.get(key);
                    if (isOlderAdviceThread(note, previous)) continue;
                    advicePriorityChanged ||= (!previous && discussionNeedsAdvice(note)) ||
                        !!previous && discussionNeedsAdvice(previous) !== discussionNeedsAdvice(note);
                    if (visible.has(key)) discussionFeedPending.delete(key);
                    if (!previous || (!visible.has(key) && discussionActivityTimestamp(note) > discussionActivityTimestamp(previous)))
                        discussionFeedPending.add(key);
                    discussionFeedNotes.set(key, note);
                    discussionFeedUpdates.delete(key);
                }
                if (advicePriorityChanged || participantState?.readContext) reconcileAdviceFeedOrder();
            }
        }
        if (linkedDiscussionThread) {
            const key = discussionPermalink(linkedDiscussionThread);
            if (!discussionFeedNotes.has(key)) discussionFeedNotes.set(key, linkedDiscussionThread);
            if (!discussionFeedOrder.includes(key)) discussionFeedOrder.push(key);
        }
    }

    function revealDiscussionHistoryThrough(count: number): void {
        if (count <= discussionFeedVisible) return;
        // Paging and permalinks reveal existing conversations. Only fresh activity gets an arrival animation.
        window.LwcLmxDiscussion?.rememberPosts(discussionFeedOrder.slice(discussionFeedVisible, count));
        discussionFeedVisible = count;
    }

    async function loadDiscussionFeed(manual: boolean): Promise<void> {
        if (discussionFeedLoading || (!discussionFeedHasHistory && discussionFeedVisible >= discussionFeedOrder.length)) return;
        if (manual) discussionFeedAutoBatches = DISCUSSION_AUTO_BATCHES;
        else discussionFeedAutoBatches++;
        const generation = discussionFeedGeneration;
        const acceptedGeneration = stateAcceptanceGeneration;
        const button = requiredButton("lmxFeedOlder");
        const focused = document.activeElement === button;
        const firstNewIndex = discussionFeedVisible;
        let userInterrupted = false;
        discussionFeedError = false;
        if (discussionFeedVisible + DISCUSSION_BATCH_SIZE > discussionFeedOrder.length && discussionFeedHasHistory) {
            const interactionListeners = new AbortController();
            if (manual && focused) {
                for (const event of ["wheel", "touchmove", "pointerdown", "keydown"])
                    document.addEventListener(event, () => { userInterrupted = true; },
                        { capture: true, passive: true, signal: interactionListeners.signal });
            }
            discussionFeedLoading = true;
            updateDiscussionFeedControls();
            try {
                const page = await fetchDiscussionHistory(generation, acceptedGeneration);
                if (!page) return;
                if (generation !== discussionFeedGeneration || acceptedGeneration !== stateAcceptanceGeneration) return;
                if (page.nextCursor && JSON.stringify(page.nextCursor) === JSON.stringify(discussionFeedBefore))
                    throw invalidApiResponse(`${API}/discussion/feed`);
                let advicePriorityChanged = false;
                for (const thread of page.threads) {
                    const note = thread.note || (thread.systemPost ? systemDiscussionThread(thread.systemPost) : null);
                    if (!note) continue;
                    const key = discussionPermalink(note);
                    const previous = discussionFeedNotes.get(key);
                    if (isOlderAdviceThread(note, previous)) continue;
                    advicePriorityChanged ||= discussionNeedsAdvice(note) || !!previous && discussionNeedsAdvice(previous);
                    discussionFeedNotes.set(key, note);
                    if (!discussionFeedOrder.includes(key)) discussionFeedOrder.push(key);
                }
                if (advicePriorityChanged) reconcileAdviceFeedOrder();
                discussionFeedBefore = page.nextCursor;
                discussionFeedHasHistory = !!page.nextCursor;
            } catch {
                if (generation === discussionFeedGeneration) discussionFeedError = true;
            } finally {
                interactionListeners.abort();
                if (generation === discussionFeedGeneration) {
                    discussionFeedLoading = false;
                    updateDiscussionFeedControls();
                }
            }
        }
        if (generation !== discussionFeedGeneration) return;
        revealDiscussionHistoryThrough(Math.min(discussionFeedOrder.length, discussionFeedVisible + DISCUSSION_BATCH_SIZE));
        renderNotes(currentDiscussionNotes(), !!participantState);
        // Keyboard activation continues into the newly appended content. Automatic loads never take focus.
        if (manual && focused && !userInterrupted &&
            (document.activeElement === button || document.activeElement === document.body)) {
            const key = discussionFeedOrder[firstNewIndex];
            const next = Array.from(document.querySelectorAll<HTMLElement>("#lmxNotes > article"))
                .find(article => article.dataset.feedKey === key);
            const fallback = button.hidden ? document.getElementById("lmxFeedCaughtUp") : button;
            (next || fallback)?.focus({ preventScroll: true });
        }
    }

    async function fetchDiscussionHistory(generation: number, acceptedGeneration: number): Promise<DiscussionFeedPage | null> {
        let cursor = discussionFeedBefore;
        let restarts = 0;
        const added = new Map<string, DiscussionThreadResult>();
        const cursors = new Set<string>();
        const token = accessToken;
        while (true) {
            let page: DiscussionFeedPage;
            try { page = await postJson(`${API}/discussion/feed`, { accessToken: token, before: cursor }); }
            catch (error) {
                if (hasProperties(error, "status", "code") && error.status === 409 && error.code === "discussion_feed_changed" && restarts++ < 2) {
                    cursor = null; cursors.clear(); added.clear(); continue;
                }
                throw error;
            }
            if (generation !== discussionFeedGeneration || acceptedGeneration !== stateAcceptanceGeneration || token !== accessToken) return null;
            const signature = JSON.stringify(page.nextCursor);
            if (page.nextCursor && (cursors.has(signature) || signature === JSON.stringify(cursor)))
                throw invalidApiResponse(`${API}/discussion/feed`);
            cursors.add(signature);
            const oldPriorities = new Map(page.threads.map(thread => {
                const note = thread.note || systemDiscussionThread(thread.systemPost!);
                return [discussionPermalink(note), discussionUnreadPriority(note)] as const;
            }));
            acceptDiscussionReadContext(page.readContext);
            for (const thread of page.threads) {
                const note = thread.note || (thread.systemPost ? systemDiscussionThread(thread.systemPost) : null);
                if (!note) continue;
                const key = discussionPermalink(note);
                const previous = discussionFeedNotes.get(key);
                const priorityIncreased = discussionUnreadPriority(note) > (oldPriorities.get(key) || 0);
                if (restarts && !previous && (discussionUnreadPriority(note) || discussionNeedsAdvice(note))) {
                    discussionFeedUpdates.set(key, note);
                    discussionFeedPending.add(key);
                } else if (!previous) added.set(key, thread);
                else if (restarts && !isOlderAdviceThread(note, previous) &&
                    (priorityIncreased || JSON.stringify(note) !== JSON.stringify(previous))) {
                    discussionFeedUpdates.set(key, note);
                    discussionFeedPending.add(key);
                }
            }
            cursor = page.nextCursor;
            if (!cursor || added.size >= DISCUSSION_BATCH_SIZE) break;
        }
        return { threads: Array.from(added.values()), nextCursor: cursor };
    }

    function updateDiscussionFeedControls(): void {
        document.getElementById("lmxDiscussionBrowse")!.hidden = !discussionFeedOrder.length;
        requiredButton("lmxFeedCompact").hidden = !discussionFeedOrder.length;
        const remaining = discussionFeedVisible < discussionFeedOrder.length || discussionFeedHasHistory;
        const older = requiredButton("lmxFeedOlder");
        older.hidden = !remaining && !discussionFeedLoading;
        older.disabled = discussionFeedLoading;
        older.setAttribute("aria-busy", String(discussionFeedLoading));
        older.querySelector("span")!.textContent = discussionFeedLoading ? "Loading…" : discussionFeedError ? "Retry loading posts" : "Load older posts";
        older.querySelector("i")!.className = discussionFeedError ? "fas fa-rotate-right" : "fas fa-chevron-down";
        const status = document.getElementById("lmxFeedStatus")!;
        status.textContent = discussionFeedError ? "Couldn’t load older posts." : "";
        document.getElementById("lmxFeedCaughtUp")!.hidden = remaining || discussionFeedLoading || !discussionFeedOrder.length;
        const fresh = requiredButton("lmxFeedNew");
        fresh.hidden = !discussionFeedPending.size;
        fresh.querySelector("span")!.textContent = `New posts${discussionFeedPending.size ? ` · ${discussionFeedPending.size}` : ""}`;
        watchDiscussionFeedEnd?.(remaining && !discussionFeedLoading && !discussionFeedError && discussionFeedAutoBatches < DISCUSSION_AUTO_BATCHES);
    }

    function discussionFeedAnchor(): { key: string; top: number } | null {
        const article = Array.from(document.querySelectorAll<HTMLElement>("#lmxNotes article[data-feed-key]"))
            .find(element => element.getBoundingClientRect().bottom > 0 && element.getBoundingClientRect().top < innerHeight);
        return article ? { key: article.dataset.feedKey!, top: article.getBoundingClientRect().top } : null;
    }

    function restoreDiscussionFeedAnchor(anchor: { key: string; top: number } | null): void {
        if (!anchor) return;
        const article = Array.from(document.querySelectorAll<HTMLElement>("#lmxNotes article[data-feed-key]"))
            .find(element => element.dataset.feedKey === anchor.key);
        if (article) window.scrollBy({ top: article.getBoundingClientRect().top - anchor.top, behavior: "instant" });
    }

    function saveDiscussionFeedPosition(): void {
        if (!discussionFeedOwner || !discussionFeedOrder.length) return;
        try {
            sessionStorage.setItem(DISCUSSION_FEED_STORAGE_KEY, JSON.stringify({
                owner: discussionFeedOwner, savedAt: Date.now(), notes: Array.from(discussionFeedNotes.values()),
                order: discussionFeedOrder, visible: discussionFeedVisible, autoBatches: discussionFeedAutoBatches,
                rankedAt: discussionFeedRankedAt, before: discussionFeedBefore, hasHistory: discussionFeedHasHistory,
                pending: Array.from(discussionFeedPending), anchor: discussionFeedAnchor(),
                compact: compactDiscussion, replyVisibility: Object.fromEntries(discussionReplyVisibility),
                updates: Array.from(discussionFeedUpdates.values())
            }));
        } catch { /* The live feed still works when session storage is unavailable. */ }
    }

    // The feed is paginated, but the board includes every confirmed participant, even resting ones.
    // A missing thread alone may just have moved to an older page.
    function removedDiscussionAuthor(board: PublicState) {
        const participants = new Set(board.leaderboard.map(row => row.participantId));
        return (item: ParticipantNote | DiscussionReply) => !!board.discussionSnapshot &&
            !("kind" in item && item.kind === "announcement") && !participants.has(item.participantId);
    }

    // An older thread can survive its reply author. Also clear any quoted preview
    // and earlier reply pages, which have their own cache outside the saved feed.
    function pruneRemovedDiscussionReplies(removed: (reply: DiscussionReply) => boolean): boolean {
        const deleted = new Set<string>();
        const threads = new Set([...discussionFeedNotes.values(), ...discussionFeedUpdates.values(),
            ...(linkedDiscussionThread ? [linkedDiscussionThread] : [])]);
        const check = (reply: DiscussionReply) => { if (removed(reply)) deleted.add(reply.id); };
        for (const note of threads) {
            note.replies?.forEach(check);
            note.advice?.replies.forEach(check);
        }
        for (const page of discussionReplyCache.values()) page.byId.forEach(check);
        if (!deleted.size) return false;

        for (const id of deleted) reconcileDiscussionReplyReference(id, null);
        const keep = (reply: DiscussionReply) => !deleted.has(reply.id);
        for (const note of threads) {
            const page = discussionReplyCache.get(discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId));
            const affected = new Set(note.replies?.filter(removed).map(reply => reply.id));
            page?.byId.forEach(reply => { if (!keep(reply)) affected.add(reply.id); });
            if (affected.size) {
                note.replyCount = Math.max(0, effectiveDiscussionReplyCount(note) - affected.size);
                if (note.replies) note.replies = note.replies.filter(keep);
            }
            if (note.advice) note.advice.replies = note.advice.replies.filter(keep);
        }
        for (const page of discussionReplyCache.values()) {
            for (const id of deleted) if (page.byId.delete(id)) page.latestKnownReplyCount--;
        }
        return true;
    }

    function restoreDiscussionFeedPosition(owner: string): void {
        try {
            const saved = JSON.parse(sessionStorage.getItem(DISCUSSION_FEED_STORAGE_KEY) || "null") as {
                owner?: string; savedAt?: number; notes?: unknown[]; order?: string[]; visible?: number;
                autoBatches?: number; rankedAt?: number; before?: DiscussionFeedCursor | null; hasHistory?: boolean;
                pending?: string[]; updates?: unknown[]; anchor?: { key: string; top: number } | null;
                compact?: boolean; replyVisibility?: Record<string, boolean>;
            } | null;
            if (!saved || saved.owner !== owner || !saved.savedAt || Date.now() - saved.savedAt > 30 * 60_000 ||
                !Array.isArray(saved.notes) || !Array.isArray(saved.order) || !saved.rankedAt) return;
            const board = participantState?.public ?? publicState;
            if (!board) return;
            const removed = removedDiscussionAuthor(board);
            for (const note of saved.notes.filter(isParticipantNote))
                if (!removed(note)) discussionFeedNotes.set(discussionPermalink(note), note);
            if (Array.isArray(saved.updates))
                for (const note of saved.updates.filter(isParticipantNote))
                    if (!removed(note)) discussionFeedUpdates.set(discussionPermalink(note), note);
            pruneRemovedDiscussionReplies(removed);
            discussionFeedOrder = saved.order.filter(key => typeof key === "string" && discussionFeedNotes.has(key));
            compactDiscussion = saved.compact === true;
            for (const [key, visible] of Object.entries(saved.replyVisibility || {}))
                if (typeof visible === "boolean" && discussionFeedNotes.has(key)) discussionReplyVisibility.set(key, visible);
            discussionFeedVisible = Math.max(DISCUSSION_BATCH_SIZE, Math.min(saved.visible || DISCUSSION_BATCH_SIZE, discussionFeedOrder.length));
            discussionFeedAutoBatches = Math.max(1, Math.min(saved.autoBatches || 1, DISCUSSION_AUTO_BATCHES));
            discussionFeedRankedAt = saved.rankedAt;
            discussionFeedBefore = isDiscussionFeedCursor(saved.before) ? saved.before : null;
            discussionFeedHasHistory = !!saved.hasHistory;
            for (const key of saved.pending || [])
                if (discussionFeedNotes.has(key) || discussionFeedUpdates.has(key)) discussionFeedPending.add(key);
            if ((!isDiscussionHash() || (location.hash === "#discussion" && history.state?.lmxDiscussion)) &&
                saved.anchor && typeof saved.anchor.key === "string" && Number.isFinite(saved.anchor.top))
                discussionFeedRestoredAnchor = saved.anchor;
        } catch { /* Ignore an expired or incomplete bookmark. */ }
    }

    function wireAccessTabs() {
        document.querySelectorAll<HTMLButtonElement>("[data-lmx-access-tab]").forEach(button => {
            button.addEventListener("click", () => {
                setAccessTab(button.dataset.lmxAccessTab === "signin" ? "signin" : "signup");
            });
            button.addEventListener("keydown", event => {
                handleAccessTabKeydown(event, button);
            });
        });
    }

    let accessCardAnimations: Animation[] = [];

    function setAccessTab(next: AccessTab): void {
        if (next === accessTab) return;
        const card = document.querySelector<HTMLElement>(".lmx-action-card");
        // Capture the visible height before canceling only our previous effects.
        // Measure the new natural height after cancellation so rapid reversals
        // cannot keep animating toward the panel that was just hidden.
        const before = card?.getBoundingClientRect().height || 0;
        accessCardAnimations.forEach(animation => animation.cancel());
        accessCardAnimations = [];
        accessTab = next;
        renderPanels(publicState || {});
        morphAccessCard(card, before, next);
    }

    // Switching between Sign up and Sign in: the card glides to its new height
    // and the incoming panel slides in from the side of its tab.
    function morphAccessCard(card: HTMLElement | null, before: number, tab: "signin" | "signup"): void {
        if (!card || !before || typeof card.animate !== "function"
            || window.matchMedia("(prefers-reduced-motion: reduce)").matches
            || document.documentElement.dataset.lwcMotion === "off") return;
        const after = card.getBoundingClientRect().height;
        if (Math.abs(after - before) > 1) {
            const height = card.animate(
                [{ height: `${before}px`, overflow: "hidden" }, { height: `${after}px`, overflow: "hidden" }],
                { duration: 280, easing: "cubic-bezier(0.2, 0, 0, 1)" });
            // The taller panel can push focus above the viewport after native
            // scrolling. The user may already have tabbed into the new form.
            height.onfinish = () => revealActionCardFocus(card);
            accessCardAnimations.push(height);
        }
        const panel = document.getElementById(tab === "signin" ? "lmxResendPanel" : "lmxSignupPanel");
        const from = tab === "signin" ? 18 : -18;
        if (panel) accessCardAnimations.push(panel.animate(
            [{ transform: `translateX(${from}px)` }, { transform: "none" }],
            { duration: 260, easing: "cubic-bezier(0, 0, 0, 1)" }));
    }

    function wireIdentityControls() {
        const scopes: readonly IdentityScope[] = ["signup"];
        scopes.forEach(scope => {
            document.querySelectorAll<HTMLInputElement>(`input[name="${identityRadioName(scope)}"]`).forEach(input => {
                input.addEventListener("change", () => updateIdentityScope(scope));
            });
            updateIdentityScope(scope);
        });
    }

    function identityRadioName(scope: IdentityScope): string {
        return scope === "edit" ? "lmxEditIdentity" : "lmxSignupIdentity";
    }

    function identityPrefix(scope: IdentityScope): string {
        return scope === "edit" ? "lmxEdit" : "lmxSignup";
    }

    function getIdentityMode(scope: IdentityScope): IdentityMode {
        return document.querySelector<HTMLInputElement>(`input[name="${identityRadioName(scope)}"]:checked`)?.value === "athlete"
            ? "athlete"
            : "participant";
    }

    function updateIdentityScope(scope: IdentityScope): void {
        const prefix = identityPrefix(scope);
        const athleteMode = getIdentityMode(scope) === "athlete";
        const usernameField = document.getElementById(`${prefix}UsernameField`);
        const athleteField = document.getElementById(`${prefix}AthleteField`);
        const usernameInput = optionalInput(`${prefix}Name`);
        const athleteInput = optionalInput(`${prefix}Athlete`);

        usernameField?.classList.toggle("lmx-hidden", athleteMode);
        athleteField?.classList.toggle("lmx-hidden", !athleteMode);

        if (usernameInput) {
            usernameInput.required = !athleteMode;
            usernameInput.disabled = athleteMode;
            if (athleteMode) usernameInput.setCustomValidity?.("");
        }

        if (athleteInput) {
            athleteInput.required = athleteMode;
            athleteInput.disabled = !athleteMode;
            if (!athleteMode) athleteInput.setCustomValidity?.("");
        }
    }

    function getIdentityDisplayName(scope: IdentityScope): string {
        if (getIdentityMode(scope) !== "athlete")
            return optionalInput(`${identityPrefix(scope)}Name`)?.value.trim() || "";

        const athleteInputId = `${identityPrefix(scope)}Athlete`;
        return getAthleteSelectorDisplayName(athleteInputId);
    }

    function wireSignInForm(): void {
        const form = requiredForm("lmxResendForm");
        const resendEmailInput = requiredInput("lmxResendEmail");
        const button = requiredButton("lmxResendButton");
        const status = requiredElement("lmxResendStatus", HTMLElement);
        let sending = false;
        let retryEmail = "";
        let feedback = "";
        wireEmailValidityReset(resendEmailInput);

        function renderAction(): void {
            button.setAttribute("aria-disabled", String(sending));
            button.setAttribute("aria-busy", String(sending));
            form.setAttribute("aria-busy", String(sending));
            setText("lmxResendButtonText", sending ? "Sending…"
                : retryEmail && normalizeEmailValue(resendEmailInput.value) === retryEmail ? "Retry" : "Send check-in link");
        }

        function showFeedback(text: string, isError: boolean): void {
            feedback = text;
            setStatus("lmxResendStatus", text, isError);
        }

        resendEmailInput.addEventListener("input", () => {
            retryEmail = "";
            // The same status also hosts access-loading notices.
            if (feedback && status.textContent === feedback) setStatus("lmxResendStatus", "", false);
            feedback = "";
            renderAction();
        });

        form.addEventListener("submit", async event => {
            event.preventDefault();
            if (sending) return;
            const resendEmail = validateEmailInput(resendEmailInput);
            if (!resendEmail) return;

            retryEmail = "";
            showFeedback("", false);
            sending = true;
            renderAction();
            try {
                await postJson(`${API}/resend`, { email: resendEmail });
                // Unconfirmed participants receive a confirmation link instead of an access link.
                showFeedback(`Check ${resendEmail} for a link to continue.`, false);
            } catch (err) {
                retryEmail = resendEmail;
                const explanation = hasProperties(err, "status") && (err.status === 400 || err.status === 429)
                    ? messageOf(err) : "Couldn’t confirm the email was sent. Try again.";
                showFeedback(normalizeEmailValue(resendEmailInput.value) === resendEmail
                    ? explanation : `${resendEmail}: ${explanation}`, true);
            } finally {
                sending = false;
                renderAction();
            }
        });
    }

    function normalizeEmailInput(input: HTMLInputElement | null): string {
        const normalized = normalizeEmailValue(input?.value || "");
        if (input) input.value = normalized;
        return normalized;
    }

    function validateEmailInput(input: HTMLInputElement | null): string | null {
        const normalized = normalizeEmailInput(input);
        if (!input) return normalized;

        input.setCustomValidity("");
        if (!normalized) return normalized;
        if (isEmailAddress(normalized)) return normalized;

        input.setCustomValidity("Enter a valid email address.");
        input.reportValidity?.();
        input.focus();
        return null;
    }

    function wireEmailValidityReset(input: HTMLInputElement | null): void {
        input?.addEventListener("input", () => input.setCustomValidity(""));
    }

    function isEmailAddress(value: string): boolean {
        const input = document.createElement("input");
        input.type = "email";
        input.value = String(value || "");
        return input.validity.valid;
    }

    function normalizeEmailValue(value: string): string {
        let normalized = String(value || "").trim();
        const bracketMatch = /<([^<>]+)>/.exec(normalized);
        if (bracketMatch) {
            normalized = bracketMatch[1]?.trim() || "";
        }

        if (/^mailto:/i.test(normalized)) {
            normalized = normalized.replace(/^mailto:/i, "").split("?")[0]?.trim() || "";
        }

        return normalized;
    }

    function getIdentityAthletePayload(scope: IdentityScope): string | null {
        if (getIdentityMode(scope) !== "athlete")
            return null;

        return getRequiredAthleteSelectorPayload(`${identityPrefix(scope)}Athlete`);
    }

    async function consumeUrlTokens() {
        const params = new URLSearchParams(window.location.search || "");
        let shouldClean = false;

        if (params.has("token")) {
            const token = params.get("token") || "";
            if (token.length > 0) {
                accessToken = token;
                accessLoading = true;
                checkInDialogDismissed = false;
                safeStorageSet(STORAGE_KEY, accessToken);
                shouldClean = true;
                renderAccessLoading();
            }
        }

        if (params.has("confirm")) {
            const result = await postJson(`${API}/confirm`, { token: params.get("confirm") || "" });
            accessToken = result.accessToken;
            safeStorageSet(STORAGE_KEY, accessToken);
            acceptParticipantState(result.state);
            setStatus("lmxSignupStatus", "You're in.", false);
            shouldClean = true;
        }

        if (params.has("stop")) {
            const scope = params.get("scope");
            accessTab = "signin";
            checkInDialogDismissed = true;
            if (scope) {
                // Retired scoped stop links are deliberately harmless and leave the daily setting unchanged.
                setStatus(
                    "lmxEmailActionStatus",
                    "This email preference link has been retired. Your Challenge emails are unchanged.",
                    false);
            } else {
                try {
                    const result = await postJson(`${API}/stop-emails`, { token: params.get("stop") || "" });
                    setStatus("lmxEmailActionStatus", result.message, false);
                } catch (err) {
                    setStatus("lmxEmailActionStatus", hasProperties(err, "status")
                        ? messageOf(err) : "Couldn’t confirm your email preference. Try the link again.", true);
                }
            }
            shouldClean = true;
        }

        if (shouldClean) {
            window.history.replaceState({}, "", window.location.pathname);
        }
    }

    async function refreshState() {
        if (participantState && publicState) {
            accessLoading = false;
            renderAll();
            return;
        }

        if (accessToken) {
            accessLoading = true;
            renderAccessLoading();
            try {
                const result = await postJson(`${API}/participant`, { token: accessToken });
                acceptParticipantState(result);
                accessLoading = false;
                renderAll();
                return;
            } catch (err) {
                if (isAuthFailure(err)) {
                    safeStorageRemove(STORAGE_KEY);
                    accessToken = null;
                    accessLoading = false;
                    accessTab = "signin";
                } else {
                    setStatus("lmxResendStatus", "Your private console did not load yet. Refresh to try again.", true);
                    accessLoading = false;
                    accessTab = "signin";
                }
            }
        }

        if (!publicState) {
            await refreshPublicOnly();
        } else {
            participantState = null;
            profileTimeZoneDraft = null;
            accessLoading = false;
            renderAll();
        }
    }

    async function refreshPublicOnly(options: RefreshPublicOptions = {}): Promise<void> {
        const keepParticipant = !!(options && options.keepParticipant);
        const result = await getJson(`${API}/state`);
        acceptPublicState(result);
        if (!keepParticipant) {
            participantState = null;
            profileTimeZoneDraft = null;
        }
        renderAll();
    }

    function acceptParticipantState(state: ParticipantState): void {
        const timeZoneId = preferredTimeZoneId(state.participant.timeZoneId || "UTC");
        if (!profileTimeZoneDraft || profileTimeZoneDraft.participantId !== state.participant.id) {
            profileTimeZoneDraft = { participantId: state.participant.id, timeZoneId, saving: false, unconfirmed: false, error: "" };
        } else if (!profileTimeZoneDraft.saving && !hasProfileTimeZoneChanges()) {
            profileTimeZoneDraft.timeZoneId = timeZoneId;
            profileTimeZoneDraft.error = "";
        }
        if (profilePictureDraft && (profilePictureDraft.participantId !== state.participant.id || state.participant.athleteSlug || state.participant.athleteUrl)) {
            clearProfilePictureDraft();
        }
        for (const [key, draft] of discussionDrafts) {
            if (draft.participantId === state.participant.id) continue;
            discussionDrafts.delete(key);
            if (activeDiscussionDraft?.key === key) activeDiscussionDraft = null;
        }
        const eligibleKeys = new Set(state.eligibleDays.map(day => checkInDraftKey(day, state.participant.id)));
        if (discussionFeedOwner === state.participant.id)
            for (const form of discussionPostEditors.values()) eligibleKeys.add(checkInDayKey(form));
        const sameParticipant = participantState?.participant.id === state.participant.id;
        for (const key of new Set([...checkInDrafts.keys(), ...pendingNotePhotos.keys(), ...checkInResetUndo.keys(), ...checkInErrors.keys(), ...checkInSubmissions.keys()])) {
            if (eligibleKeys.has(key)) continue;
            // A timezone change can temporarily hide a day. Its draft, photos and
            // retry state still belong to that participant and date until they return.
            if (sameParticipant && (checkInDrafts.has(key) || checkInResetUndo.has(key) || checkInSubmissions.has(key))) continue;
            checkInDrafts.delete(key);
            checkInResetUndo.delete(key);
            checkInErrors.delete(key);
            checkInSubmissions.delete(key);
            clearPendingNotePhotos(key);
        }
        invalidateDiscussionReplyCachesForAuthoritativeState([
            state.notes,
            state.public.notes,
            systemDiscussionThreads(state.public),
            (state.systemDiscussionPosts || []).map(systemDiscussionThread)
        ]);
        participantState = state;
        window.clearTimeout(replyMediaTimer);
        if (state.replyMediaWaitSeconds) {
            replyMediaTimer = window.setTimeout(() => {
                if (participantState !== state) return;
                state.replyMediaWaitSeconds = 0;
                updateDiscussionDraftControls();
            }, state.replyMediaWaitSeconds * 1000);
        }
        if (discussionReadOwner !== state.participant.id) {
            discussionReadOwner = state.participant.id;
            discussionReadRevision = -1;
            discussionUnread.clear();
            discussionThreadReadRevisions.clear();
            discussionReadHolds.clear();
            discussionReadPending.clear();
            unavailableDiscussionThreads.clear();
        }
        discussionReadHolds.clear();
        acceptDiscussionReadContext(state.readContext);
        publicState = state.public;
        if (state.updatedDiscussionThread) {
            const note = state.updatedDiscussionThread;
            const key = discussionPermalink(note);
            const previous = discussionFeedNotes.get(key);
            discussionFeedNotes.set(key, note);
            discussionFeedUpdates.delete(key);
            discussionFeedPending.delete(key);
            if (linkedDiscussionThread && discussionPermalink(linkedDiscussionThread) === key) linkedDiscussionThread = note;
            if (discussionFeedOwner === state.participant.id &&
                (discussionNeedsAdvice(note) || previous && discussionNeedsAdvice(previous))) reconcileAdviceFeedOrder();
        }
        restoreDiscussionDrafts(state.participant.id);
        stateAcceptanceGeneration++;
        renderProfileTimeZoneControls();
    }

    function acceptPublicState(state: PublicState): void {
        invalidateDiscussionReplyCachesForAuthoritativeState([state.notes, systemDiscussionThreads(state)]);
        publicState = state;
        stateAcceptanceGeneration++;
    }

    function acceptDiscussionReadContext(context: DiscussionReadContext | null | undefined): boolean {
        if (!context || !participantState) return false;
        discussionReadRevision = Math.max(discussionReadRevision, context.activityRevision);
        for (const thread of context.threads) {
            const key = discussionPermalink(thread);
            if (context.activityRevision < (discussionThreadReadRevisions.get(key) ?? -1)) continue;
            discussionThreadReadRevisions.set(key, context.activityRevision);
            unavailableDiscussionThreads.delete(key);
            discussionUnread.set(key, thread);
        }
        updateDiscussionUnreadCues();
        return true;
    }

    function discussionUnreadFor(note: Pick<ParticipantNote, "participantId" | "challengeDay" | "systemPostId">): DiscussionUnreadThread | undefined {
        return participantState?.participant.id === discussionReadOwner ? discussionUnread.get(discussionPermalink(note)) : undefined;
    }

    function discussionUnreadPriority(note: ParticipantNote): number {
        if (participantState?.participant.id !== discussionReadOwner) return 0;
        return Math.max(discussionUnreadFor(note)?.unreadCount ? discussionUnreadFor(note)!.latestRelevantAtUnixMs : 0,
            discussionReadHolds.get(discussionPermalink(note)) || 0);
    }

    function discussionUnreadLink(note: Pick<ParticipantNote, "participantId" | "challengeDay" | "systemPostId">): { label: string; href: string } | null {
        const unread = discussionUnreadFor(note);
        if (!unread?.unreadCount) return null;
        const count = unread.unreadCount - Number(unread.hasOpeningMention);
        return { label: unread.hasOpeningMention ? "New mention" : `${count} new ${count === 1 ? "reply" : "replies"}`,
            href: discussionPermalink(note) + (unread.hasOpeningMention ? "" : `/reply/${encodeURIComponent(unread.firstUnreadReplyId!)}`) };
    }

    function updateDiscussionUnreadCues(): void {
        // The server supplies partial read contexts, so signal activity without promising a total.
        document.getElementById("lmxDiscussionUnread")!.hidden = participantState?.participant.id !== discussionReadOwner ||
            !Array.from(discussionUnread.values()).some(thread => thread.unreadCount > 0);
        document.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id]").forEach(article => {
            const note = { participantId: article.dataset.discussionPostParticipantId || "", challengeDay: Number(article.dataset.discussionPostChallengeDay),
                systemPostId: article.dataset.discussionSystemPostId || null };
            const unread = discussionUnreadFor(note);
            article.classList.toggle("lmx-has-unread", !!unread?.unreadCount);
            const link = article.querySelector<HTMLAnchorElement>(".lmx-discussion-count");
            if (link) {
                const cue = discussionUnreadLink(note);
                if (!link.dataset.readLabel) link.dataset.readLabel = link.textContent || "";
                if (!link.dataset.readHref) link.dataset.readHref = `${discussionPermalink(note)}/replies`;
                link.textContent = cue?.label || link.dataset.readLabel;
                link.parentElement?.toggleAttribute("data-empty", !cue && link.dataset.readLabel.startsWith("0 "));
                link.href = cue?.href || link.dataset.readHref;
                link.classList.toggle("lmx-unread-link", !!cue);
                link.setAttribute("aria-label", cue ? `Unread: ${cue.label}` : `View ${link.dataset.readLabel}`);
            }
            article.querySelectorAll<HTMLElement>("[data-discussion-reply-id]").forEach(reply => {
                const isUnread = !!unread?.notifications.some(item => item.sourceReplyId === reply.dataset.discussionReplyId);
                reply.classList.toggle("lmx-unread-message", isUnread);
                reply.tabIndex = isUnread ? 0 : -1;
                const meta = reply.querySelector(".lmx-discussion-reply-byline");
                let marker = meta?.querySelector("[data-unread-marker]");
                if (isUnread && meta && !marker) {
                    marker = document.createElement("span"); marker.className = "lmx-unread-marker";
                    marker.setAttribute("data-unread-marker", ""); marker.setAttribute("role", "img"); marker.setAttribute("aria-label", "Unread");
                    meta.append(marker);
                } else if (!isUnread) marker?.remove();
            });
        });
    }

    function wireDiscussionHoverRead(): void {
        if (typeof IntersectionObserver !== "function") return;
        const feed = document.getElementById("lmxNotes")!;
        let hover: {
            article: HTMLElement; owner: string; started: number; observer: { disconnect(): void };
            revision: number; seen: Set<string | null>;
        } | null = null;
        const cancel = () => {
            hover?.observer.disconnect();
            hover = null;
        };

        // Scrolling a new card under a stationary pointer isn't a hover gesture.
        feed.addEventListener("pointermove", event => {
            if (event.pointerType !== "mouse" || event.buttons || !participantState ||
                !(event.target instanceof Element) || hover?.article.contains(event.target)) return;
            cancel();
            const article = event.target.closest<HTMLElement>("article.lmx-has-unread[data-feed-key]");
            if (!article) return;
            // Remember which messages came into view, even in a thread taller than the screen.
            const seen = new Set<string | null>();
            const targets = Array.from(article.querySelectorAll(".lmx-unread-message"));
            if (discussionUnread.get(article.dataset.feedKey!)?.hasOpeningMention) {
                const opening = article.querySelector(".lmx-advice-context > p") ?? article.querySelector(":scope > p, .lmx-advice-story > p");
                if (opening) targets.push(opening);
            }
            if (!targets.length) return;
            const observer = window.lwcObserveVisiblePortion(targets, {
                ratio: .5, viewportRatio: .5, header: document.getElementById("site-sticky-header")
            }, target => seen.add((target as HTMLElement).dataset.discussionReplyId ?? null));
            hover = { article, owner: participantState.participant.id, started: performance.now(), observer, revision: discussionReadRevision, seen };
        });
        // Only crossing the outer thread boundary counts. Keep clicks and drags separate.
        feed.addEventListener("pointerleave", event => {
            if (!hover || event.target !== hover.article || event.pointerType !== "mouse") return;
            if (!event.buttons && !document.hidden && hover.owner === participantState?.participant.id &&
                performance.now() - hover.started >= 200 && hover.seen.size && hover.article.getClientRects().length)
                void acknowledgeDiscussion(hover.article, undefined, hover);
            cancel();
        }, true);
        feed.addEventListener("pointerdown", cancel);
        feed.addEventListener("pointercancel", cancel);
        window.addEventListener("blur", cancel);
        document.addEventListener("visibilitychange", cancel);
    }

    async function acknowledgeDiscussion(article: HTMLElement, onlyReplyId?: string,
        hover?: { revision: number; seen: ReadonlySet<string | null> }): Promise<void> {
        if (!accessToken || !participantState) return;
        const token = accessToken;
        const owner = participantState.participant.id;
        const target = { postParticipantId: article.dataset.discussionPostParticipantId || "",
            challengeDay: Number(article.dataset.discussionPostChallengeDay), systemPostId: article.dataset.discussionSystemPostId || null };
        const key = discussionPermalink({ ...target, participantId: target.postParticipantId });
        const unread = discussionUnread.get(key);
        if (!unread?.unreadCount) return;
        const revealed = new Set(Array.from(article.querySelectorAll<HTMLElement>("[data-discussion-reply-id]"))
            .filter(reply => !reply.hidden && !!reply.getClientRects().length && (!onlyReplyId || reply.dataset.discussionReplyId === onlyReplyId))
            .map(reply => reply.dataset.discussionReplyId));
        const observedRevision = hover?.revision ?? discussionReadRevision;
        const ids = unread.notifications.filter(item => item.sourceReplyId === null ? !onlyReplyId : revealed.has(item.sourceReplyId))
            .filter(item => item.sourceReplyId !== null || !article.querySelector(".lmx-advice-context:not([open])"))
            .filter(item => item.createdRevision <= observedRevision && (!hover || hover.seen.has(item.sourceReplyId))).map(item => item.id)
            .filter(id => !discussionReadPending.has(JSON.stringify([key, id])));
        if (!ids.length) return;
        // Do not resubmit IDs already being saved; clicks on other messages can still proceed.
        const pendingKeys = ids.map(id => JSON.stringify([key, id]));
        pendingKeys.forEach(pendingKey => discussionReadPending.add(pendingKey));
        try {
            for (let offset = 0; offset < ids.length; offset += 100) {
                const result = await postJson(`${API}/discussion/read`, { accessToken: token, ...target, observedRevision, notificationIds: ids.slice(offset, offset + 100) });
                if (accessToken !== token || participantState?.participant.id !== owner) return;
                if (result.acknowledgedIds.length) {
                    discussionReadHolds.set(key, Math.max(discussionReadHolds.get(key) || 0, unread.latestRelevantAtUnixMs));
                    stateAcceptanceGeneration++;
                    discussionFeedAcceptedGeneration = stateAcceptanceGeneration;
                }
                acceptDiscussionReadContext(result.readContext);
                if (selectedMatch?.dataset.thread === key && discussionUnread.get(key)?.unreadCount === 0) {
                    selectedMatch.querySelector(".lmx-unread-marker")?.remove();
                }
            }
        } catch { /* Keep the unread cue. A later deliberate opening can retry. */ }
        finally { if (accessToken === token) pendingKeys.forEach(pendingKey => discussionReadPending.delete(pendingKey)); }
    }

    async function lookupDiscussionThread(note: Pick<ParticipantNote, "participantId" | "challengeDay" | "systemPostId">): Promise<DiscussionThreadResult> {
        const token = accessToken;
        const owner = participantState?.participant.id;
        if (token && participantState?.readContext) {
            const result = await postJson(`${API}/discussion/thread`, { accessToken: token, postParticipantId: note.participantId,
                challengeDay: note.challengeDay, systemPostId: note.systemPostId || null });
            if (token !== accessToken || participantState?.participant.id !== owner) throw new Error("The signed-in participant changed.");
            return result;
        }
        const query = new URLSearchParams(note.systemPostId ? { systemPostId: note.systemPostId }
            : { postParticipantId: note.participantId, challengeDay: String(note.challengeDay) });
        const result = await getJson(`${API}/discussion/thread?${query}`);
        if (!isDiscussionThreadResult(result)) throw invalidApiResponse(`${API}/discussion/thread`);
        return result;
    }

    /* --- Ritual motion --------------------------------------------------------
     * The check-in answers every tap at once, saves optimistically, and lets the
     * numbers and cells it changed move into place. Durations and curves match
     * the shared motion tokens; prefers-reduced-motion skips every animation
     * here, and none of it holds input.
     */
    const LMX_EASE_STANDARD = "cubic-bezier(0.2, 0, 0, 1)";
    const LMX_EASE_ENTER = "cubic-bezier(0, 0, 0, 1)";
    const CHECK_IN_MOMENT_MS: Record<CheckInMoment, number> = { complete: 760, saved: 900, rollback: 420 };
    const reducedMotionQuery = typeof window.matchMedia === "function" ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
    const motionChanges = reducedMotionQuery && window.matchMedia(reducedMotionQuery.media);

    function lmxMotionAllowed(): boolean {
        return !reducedMotionQuery?.matches && typeof Element.prototype.animate === "function";
    }

    function lmxAnimate(element: Element, keyframes: Keyframe[], options: KeyframeAnimationOptions): boolean {
        if (!lmxMotionAllowed()) return false;
        try {
            const token = options.easing === LMX_EASE_STANDARD ? "--lwc-ease-standard"
                : options.easing === LMX_EASE_ENTER ? "--lwc-ease-enter" : "";
            const easing = token ? getComputedStyle(document.documentElement).getPropertyValue(token).trim() : "";
            const animation = element.animate(keyframes, { ...options, ...(easing ? { easing } : {}) });
            const stop = (event: MediaQueryListEvent) => { if (event.matches) animation.cancel(); };
            motionChanges?.addEventListener("change", stop);
            void animation.finished.catch(() => {}).finally(() => motionChanges?.removeEventListener("change", stop));
            return true;
        } catch { return false; /* Motion is decoration; the state is already in place. */ }
    }

    /** Counts a number from its previous value to the new one while it slides into place. */
    function rollNumber(element: HTMLElement, from: number, to: number, format: (value: number) => string): void {
        if (from === to || !Number.isFinite(from) || !Number.isFinite(to) || !lmxMotionAllowed()) return;
        const rising = to > from;
        const start = performance.now();
        const duration = 560;
        element.dataset.lmxRolling = rising ? "up" : "down";
        const animated = lmxAnimate(element, [
            { transform: `translateY(${rising ? "0.4em" : "-0.4em"})`, opacity: 0.3 },
            { transform: "none", opacity: 1 }
        ], { duration: 280, easing: LMX_EASE_ENTER });
        if (!animated) {
            delete element.dataset.lmxRolling;
            return;
        }
        // Assistive technology reads the confirmed value throughout the visual count-up.
        const confirmed = document.createElement("span");
        confirmed.className = "visually-hidden";
        confirmed.textContent = format(to);
        element.after(confirmed);
        element.setAttribute("aria-hidden", "true");
        element.textContent = format(from);
        const finish = () => {
            element.textContent = format(to);
            delete element.dataset.lmxRolling;
            element.removeAttribute("aria-hidden");
            confirmed.remove();
        };
        const step = (now: number) => {
            if (!element.isConnected || !lmxMotionAllowed()) { finish(); return; }
            const progress = Math.min(1, Math.max(0, now - start) / duration);
            const eased = 1 - Math.pow(1 - progress, 3);
            element.textContent = format(progress >= 1 ? to : Math.round(from + ((to - from) * eased)));
            if (progress < 1) {
                try { window.requestAnimationFrame(step); } catch { finish(); }
            } else finish();
        };
        try { window.requestAnimationFrame(step); } catch { finish(); }
    }

    /** Remembers each keyed cell's state so the next render can animate only what changed. */
    function cellStates(container: ParentNode, selector: string, keyOf: (cell: HTMLElement) => string): Map<string, string> {
        const states = new Map<string, string>();
        container.querySelectorAll<HTMLElement>(selector).forEach(cell => states.set(keyOf(cell), cellStateOf(cell)));
        return states;
    }

    function cellStateOf(cell: HTMLElement): string {
        return ["empty", "full", "partial", "missed", "score-high", "score-mid", "score-low"]
            .filter(name => cell.classList.contains(name)).join(" ") + "|" + (cell.getAttribute("aria-label") || "");
    }

    function animateChangedCells(container: ParentNode, selector: string, keyOf: (cell: HTMLElement) => string, before: Map<string, string>): void {
        if (!before.size || !lmxMotionAllowed()) return;
        container.querySelectorAll<HTMLElement>(selector).forEach(cell => {
            const previous = before.get(keyOf(cell));
            if (previous === undefined || previous === cellStateOf(cell)) return;
            const emptied = cell.classList.contains("empty");
            cell.dataset.lmxChanged = emptied ? "emptied" : "filled";
            lmxAnimate(cell, emptied
                ? [{ transform: "scale(1.2)", opacity: 0.4 }, { transform: "none", opacity: 1 }]
                : [{ transform: "scale(0.35)", opacity: 0.2 }, { transform: "scale(1.16)", opacity: 1, offset: 0.62 }, { transform: "none", opacity: 1 }],
            { duration: emptied ? 240 : 360, easing: emptied ? LMX_EASE_STANDARD : LMX_EASE_ENTER });
            window.setTimeout(() => { delete cell.dataset.lmxChanged; }, 400);
        });
    }

    /** Stagger the habit history in from the latest day when the visitor opens it. */
    function playHistoryEntrance(history: HTMLElement): void {
        if (!lmxMotionAllowed()) return;
        const grid = history.querySelector<HTMLElement>(".lmx-dashboard-grid");
        if (!grid) return;
        grid.dataset.lmxEntering = "true";
        grid.querySelectorAll<HTMLElement>(".lmx-dashboard-row").forEach((row, rowIndex) => {
            const cells = Array.from(row.querySelectorAll<HTMLElement>(".lmx-category-day, .lmx-dashboard-day"));
            cells.forEach((cell, index) => {
                const fromLatest = Math.min(14, cells.length - 1 - index);
                lmxAnimate(cell, [
                    { transform: "translateY(6px) scale(0.6)", opacity: 0 },
                    { transform: "none", opacity: 1 }
                ], { duration: 240, delay: (fromLatest * 16) + (rowIndex * 22), easing: LMX_EASE_ENTER, fill: "backwards" });
            });
        });
        window.setTimeout(() => { delete grid.dataset.lmxEntering; }, 760);
    }

    function playCheckInMoment(form: HTMLFormElement, kind: CheckInMoment, elapsed = 0): void {
        if (!lmxMotionAllowed()) return;
        const key = checkInDayKey(form);
        if (elapsed === 0) checkInMoments.set(key, { kind, startedAt: performance.now() });
        const moment = checkInMoments.get(key);
        form.dataset.lmxMoment = kind;
        form.style.setProperty("--lmx-moment-offset", `${-Math.round(elapsed)}ms`);
        if (kind === "saved" && elapsed === 0) playGarden(form, "saved");
        const remaining = Math.max(0, CHECK_IN_MOMENT_MS[kind] - elapsed);
        // Board rendering and other frame callbacks can delay CSS animation
        // creation. Resolve the actual animation before arranging cleanup;
        // even a timer started in rAF can expire before the first style pass.
        requestAnimationFrame(() => {
            if (!form.isConnected || checkInMoments.get(key) !== moment || form.dataset.lmxMoment !== kind) return;
            if (elapsed === 0 && moment) moment.startedAt = performance.now();
            const finish = (): void => {
                if (!form.isConnected || checkInMoments.get(key) !== moment || form.dataset.lmxMoment !== kind) return;
                delete form.dataset.lmxMoment;
                form.style.removeProperty("--lmx-moment-offset");
                checkInMoments.delete(key);
            };
            const name = kind === "complete" ? "lmx-rail-ready" : kind === "saved" ? "lmx-card-saved" : "lmx-retry-nudge";
            const animation = form.getAnimations({ subtree: true }).find(candidate =>
                typeof CSSAnimation !== "undefined" && candidate instanceof CSSAnimation && candidate.animationName === name);
            if (animation) void animation.finished.then(finish, finish);
            else window.setTimeout(finish, remaining);
        });
    }

    /** A rebuilt card picks up a moment its predecessor was still playing. */
    function resumeCheckInMoment(form: HTMLFormElement): void {
        const key = checkInDayKey(form);
        const moment = checkInMoments.get(key);
        if (!moment) return;
        const elapsed = performance.now() - moment.startedAt;
        if (elapsed >= CHECK_IN_MOMENT_MS[moment.kind]) {
            checkInMoments.delete(key);
            return;
        }
        playCheckInMoment(form, moment.kind, elapsed);
    }

    function popHabitAnswer(question: HTMLElement, input: HTMLInputElement): void {
        const face = input.nextElementSibling;
        if (face) lmxAnimate(face, [
            { transform: "scale(0.86)" },
            { transform: "scale(1.08)", offset: 0.55 },
            { transform: "none" }
        ], { duration: 260, easing: LMX_EASE_STANDARD });
        const icon = question.querySelector(".lmx-question-icon");
        if (icon) lmxAnimate(icon, [
            { transform: "scale(0.82)" },
            { transform: "scale(1.14)", offset: 0.55 },
            { transform: "none" }
        ], { duration: 280, easing: LMX_EASE_STANDARD });
    }

    /** The plant answers its question: a hop for Yes, a sway for Somewhat, a droop for No. */
    function tendPlant(question: HTMLElement, value: number): void {
        const plant = question.querySelector(".lmx-plant-visual");
        if (!plant) return;
        // One transform on the drawing's own layer: its leaves are not repainted on the way.
        const [frames, duration] = value === 2
            ? [["translateY(0)", "translateY(-7%) rotate(-3deg)", "translateY(0) rotate(2deg)", "translateY(-2%) rotate(0)", "translateY(0)"], 480] as const
            : value === 0
                ? [["rotate(0)", "rotate(7deg)", "rotate(5deg)", "rotate(0)"], 600] as const
                : [["rotate(0)", "rotate(-3deg)", "rotate(3deg)", "rotate(0)"], 480] as const;
        lmxAnimate(plant, frames.map(transform => ({ transform, easing: "ease-in-out" })), { duration, easing: "linear" });
    }

    /** The garden rises behind its ledge as the check-in opens, and takes a bow once it is saved. */
    function playGarden(scope: ParentNode, kind: "open" | "saved"): void {
        scope.querySelectorAll(".lmx-question .lmx-plant-visual").forEach((pot, index) => {
            lmxAnimate(pot, kind === "open"
                ? [{ transform: "translateY(14%)", opacity: 0 }, { transform: "none" }]
                : [{ transform: "none", easing: "ease-out" }, { transform: "translateY(-8%)", offset: 0.45, easing: "ease-in" }, { transform: "none" }],
            { duration: kind === "open" ? 300 : 380, delay: index * 60, easing: kind === "open" ? LMX_EASE_STANDARD : "linear", fill: "backwards" });
        });
    }

    /** Undo walks each changed answer back with a short counter-turn of its habit icon. */
    function rewindHabitAnswers(form: HTMLFormElement, changed: HabitKey[]): void {
        const reset = form.querySelector("[data-checkin-reset]");
        if (reset) lmxAnimate(reset, [{ transform: "rotate(0deg)" }, { transform: "rotate(-360deg)" }], { duration: 320, easing: LMX_EASE_STANDARD });
        changed.forEach((key, index) => {
            const question = form.querySelector<HTMLElement>(`.lmx-question[data-key='${key}']`);
            if (!question) return;
            question.dataset.lmxRewind = "true";
            const icon = question.querySelector(".lmx-question-icon");
            if (icon) lmxAnimate(icon, [
                { transform: "rotate(-90deg) scale(0.8)", opacity: 0.5 },
                { transform: "none", opacity: 1 }
            ], { duration: 260, delay: index * 40, easing: LMX_EASE_ENTER, fill: "backwards" });
            window.setTimeout(() => { delete question.dataset.lmxRewind; }, 420);
        });
    }

    function withOptimisticCheckIn(state: PublicState): PublicState {
        const pending = optimisticCheckIn;
        if (!pending || participantState?.participant.id !== pending.participantId) return state;
        const index = state.leaderboard.findIndex(row => row.participantId === pending.participantId);
        if (index < 0 || !state.days.some(day => day.challengeDay === pending.challengeDay && day.date === pending.date)) return state;
        const row = state.leaderboard[index];
        if (!row) return state;
        const previous = row.cells.find(cell => cell.challengeDay === pending.challengeDay);
        const unchanged = !!previous?.checkedIn && QUESTIONS.every(question => previous[question.key] === pending.values[question.key]);
        const cell: DayCell = {
            challengeDay: pending.challengeDay,
            countsForScore: previous ? previous.countsForScore : pending.challengeDay !== 1,
            checkedIn: true,
            // The server owns scoring; an optimistic day shows its habits until the score arrives.
            score: unchanged && previous ? previous.score : null,
            ...pending.values
        };
        const cells = previous
            ? row.cells.map(item => item === previous ? cell : item)
            : [...row.cells, cell].sort((a, b) => a.challengeDay - b.challengeDay);
        const leaderboard = [...state.leaderboard];
        leaderboard[index] = { ...row, cells, checkedInDays: row.checkedInDays + (previous?.checkedIn ? 0 : 1) };
        return { ...state, leaderboard };
    }

    function displayedState(): PublicState | null {
        const state = participantState ? participantState.public : publicState;
        return state ? withOptimisticCheckIn(state) : null;
    }

    /** Re-renders the surfaces a check-in changes, without touching the forms being edited. */
    function renderCheckInEcho(): void {
        const state = displayedState();
        if (!state) return;
        renderBoardSummary(state);
        renderHeroContext(state);
        renderChallengeVisuals(state);
        renderBoard(state);
    }

    function renderAll() {
        const state = displayedState();
        if (!state) return;

        renderBoardSummary(state);
        renderHeroContext(state);
        renderChallengeVisuals(state);
        renderBoard(state);
        renderPanels(state);
        scrollDashboardToLatestDay();

        if (participantState) {
            renderParticipant(participantState);
        } else {
            renderTimeZoneSuggestion();
            renderNotes(publicDiscussionThreads(state), false);
        }

        syncCheckInDialog();
        syncAdvicePrompt();

        document.querySelector(".lmx-page")?.setAttribute("aria-busy", "false");

        scrollBoardToLatestDay();
    }

    function renderQuestionPreview() {
        const list = document.getElementById("lmxQuestionPreviewList");
        if (!list) return;

        list.innerHTML = QUESTIONS.map(q => `
            <div class="lmx-question-preview-item" data-key="${q.key}">
                <div class="lmx-question-preview-label">
                    <i class="fas ${q.icon}" aria-hidden="true"></i>
                    <span>${esc(q.text)}</span>
                </div>
            </div>`).join("");

        // Signed out, each habit tile carries its own daily question.
        for (const q of QUESTIONS) {
            const card = document.querySelector<HTMLElement>(`#lmxHabitGrid .lmx-habit-card.${q.key}`);
            if (!card || card.querySelector(".lmx-habit-question")) continue;
            card.insertAdjacentHTML("beforeend", `<p class="lmx-habit-question">${esc(q.text)}</p>`);
        }
    }

    function renderBoardSummary(state: PublicState): void {
        const preStartSignup = isPreStartSignup(state);
        const boardRows = splitLeaderboardRows(state);
        const checks = boardRows.active.reduce((sum, row) => sum + row.checkedInDays, 0);
        setText("lmxHeroStatus", phaseLabel(state.phase));
        const boardSection = document.getElementById("lmxBoardSection");
        if (boardSection) boardSection.classList.toggle("signup-roster", preStartSignup);
        if (preStartSignup) {
            setText("lmxBoardTitle", "Leaderboard");
            setText("lmxBoardMeta", `${boardRows.active.length} active people signed up · starts ${formatDateLabel(state.startDate)}`);
        } else {
            setText("lmxBoardTitle", "Leaderboard");
            const closedDay = state.days.find(day => day.challengeDay === state.scoringWindow?.endDay);
            const period = state.scoringWindow
                ? closedDay ? `14-day scores through ${formatDateLabel(closedDay.date)}` : "First reporting period open"
                : "last 2 weeks count";
            setText("lmxBoardMeta", `${boardRows.active.length} active people · ${checks} check-ins · ${period}`);
            const meta = document.getElementById("lmxBoardMeta");
            if (meta) meta.title = "Score ranks first; checked-in days and streak break ties; later days score higher; one slip can still score max, never twice in a row." +
                (state.scoringWindow ? " Standings update daily at 12:00 UTC. Open days are not included; late catch-up check-ins can update scored days." : "");
        }
    }

    function renderHeroContext(state: PublicState): void {
        const hasParticipant = !!participantState;
        const preStartSignup = isPreStartSignup(state);
        const dashboardMode = hasParticipant || !preStartSignup;
        const highlights = document.getElementById("lmxHeroHighlights");
        const life = document.getElementById("lmxLifeStrip");
        if (!highlights || !life) return;

        if (!dashboardMode) {
            toggle("lmxHeroStatus", true);
            toggle("lmxHeroMode", true);
            toggle("lmxHeroCopy", true);
            toggle("lmxHeroHighlights", true);
            toggle("lmxLifeStrip", true);
            setText("lmxHeroMode", `Starts ${formatDateLabel(state.startDate)}`);
            setText("lmxHeroCopy", "The first muscle to train is your mind.");
            highlights.className = "lmx-benefit-strip";
            highlights.setAttribute("aria-label", "Challenge benefits");
            highlights.innerHTML = `
                <strong>Fell off your habits?</strong>
                <span>Too busy for a full reset?</span>
                <span>Travel, stress, or deadlines?</span>
                <span>Perfect plans keep failing?</span>`;
            life.className = "lmx-life-strip";
            life.setAttribute("aria-label", "Real life compatible challenge");
            return;
        }

        if (!hasParticipant) {
            toggle("lmxHeroStatus", false);
            toggle("lmxHeroMode", false);
            toggle("lmxHeroCopy", true);
            toggle("lmxHeroHighlights", false);
            toggle("lmxLifeStrip", true);
            setText("lmxHeroCopy", "The first muscle to train is your mind.");
            highlights.className = "lmx-benefit-strip";
            highlights.removeAttribute("aria-label");
            highlights.innerHTML = "";
            life.className = "lmx-life-strip";
            life.setAttribute("aria-label", "Challenge compatibility");
            return;
        }

        const activeParticipantState = participantState;
        if (!activeParticipantState) return;
        const participant = activeParticipantState.participant;
        const leaderboardRows = splitLeaderboardRows(state);
        const leaderboard = participant.challengeInactive ? (state.leaderboard || []) : leaderboardRows.active;
        const rowIndex = leaderboard.findIndex(row => row.participantId === participant.id);
        const row = rowIndex >= 0 ? leaderboard[rowIndex] : null;
        toggle("lmxHeroStatus", false);
        toggle("lmxHeroMode", false);
        toggle("lmxHeroCopy", false);
        toggle("lmxHeroHighlights", true);
        toggle("lmxLifeStrip", false);
        const previous = highlights.dataset.opsParticipant === participant.id
            ? new Map(Array.from(highlights.querySelectorAll<HTMLElement>("strong[data-ops-value]")).map(value => [value.dataset.opsKey || "", Number(value.dataset.opsValue)]))
            : new Map<string, number>();
        const rank = row ? leaderboardRank(state, row) : NaN;
        highlights.className = "lmx-benefit-strip lmx-ops-strip";
        highlights.setAttribute("aria-label", "Participant status");
        highlights.dataset.opsParticipant = participant.id;
        highlights.innerHTML = [
            opsTile("Rank", row ? `#${rank}` : "-", "rank", rank),
            opsTile("Score", row ? row.totalPoints : 0, "score", row ? row.totalPoints : 0),
            opsTile("Streak", row ? row.currentStreak : 0, "streak", row ? row.currentStreak : 0)
        ].join("");
        // Rank, score and streak count to their new values instead of jumping.
        highlights.querySelectorAll<HTMLElement>("strong[data-ops-value]").forEach(value => {
            const key = value.dataset.opsKey || "";
            const from = previous.get(key);
            if (from === undefined) return;
            rollNumber(value, from, Number(value.dataset.opsValue), key === "rank" ? number => `#${number}` : String);
        });
        celebrateOpsChanges(highlights, participant.id, previous, state);
    }

    // Milestones the status tiles already show: a better rank, a longer streak,
    // and a streak that reaches a full week or the whole challenge. Each value
    // celebrates once, after its number has rolled into place.
    function celebrateOpsChanges(highlights: HTMLElement, participantId: string, previous: Map<string, number>, state: PublicState): void {
        const celebrate = window.LwcCelebrate;
        if (!celebrate || !previous.size) return;
        const tile = (key: string) => highlights.querySelector<HTMLElement>(`strong[data-ops-key="${key}"]`)?.closest<HTMLElement>(".lmx-ops-tile") || null;
        const value = (key: string) => Number(highlights.querySelector<HTMLElement>(`strong[data-ops-key="${key}"]`)?.dataset.opsValue);
        const rank = value("rank");
        const fromRank = previous.get("rank");
        if (fromRank !== undefined && Number.isFinite(rank) && Number.isFinite(fromRank) && rank < fromRank) {
            celebrate.play(tile("rank"), {
                level: rank <= 3 ? "burst" : "rise",
                tone: "gold",
                once: `lmx-rank:${participantId}:${rank}`,
                delay: 320
            });
        }
        const streak = value("streak");
        const fromStreak = previous.get("streak");
        if (fromStreak !== undefined && Number.isFinite(streak) && streak > fromStreak) {
            const fullRun = Math.max(1, Math.trunc(Number(state.durationDays) || 0));
            const milestone = streak === fullRun || streak % 7 === 0;
            celebrate.play(tile("streak"), {
                level: milestone ? "burst" : "glow",
                tone: milestone ? "gold" : "accent",
                once: `lmx-streak:${participantId}:${streak}`,
                delay: 380
            });
        }
    }

    function opsTile(label: string, value: string | number, key: string, numeric: number): string {
        const data = Number.isFinite(numeric) ? ` data-ops-key="${escAttr(key)}" data-ops-value="${escAttr(numeric)}"` : "";
        return `<div class="lmx-ops-tile">
            <span class="lmx-ops-label">${esc(label)}</span>
            <strong${data}>${esc(value)}</strong>
        </div>`;
    }

    function renderChallengeVisuals(state: PublicState): void {
        const track = document.getElementById("lmxTrack");
        if (!track) return;

        if (!participantState) {
            track.innerHTML = "";
            dashboardHistoryExpanded = false;
            return;
        }

        const participant = participantState.participant || {};
        const row = (state.leaderboard || []).find(item => item.participantId === participant.id);
        const cells = normalizeDashboardCells(row, state);
        const visibleDays = cells.length || state.durationDays || 14;
        const dayCount = Math.max(1, Math.trunc(Number(visibleDays) || 14));
        const scoringWindowDays = leaderboardScoringWindowDays(state);
        const scoringWindowCells = cells.filter(cell => isInScoringWindow(cell.challengeDay, state));
        const scoredCells = scoringWindowCells.filter(cell => cell.checkedIn && cell.countsForScore !== false);
        const categories = dashboardCategories();
        const summaries = categories.map(category => categorySummary(category, scoringWindowCells, scoredCells));
        const today = isoDateInTimeZone(new Date(), getParticipantTimeZone());
        const dayHeaders = cells.map(cell => {
            const classes = ["lmx-dashboard-day" + reportingDayClasses(cell.challengeDay, state)];
            if (cell.date === today) classes.push("today");
            if (cell.countsForScore === false) classes.push("practice");
            return `<span class="${classes.join(" ")}" title="${escAttr(dayTitle(cell) + reportingDayTitle(cell.challengeDay, state))}">${cell.challengeDay}</span>`;
        }).join("");
        const rows = summaries.map(summary => categoryDashboardRow(summary, cells, today, state)).join("");
        const sameParticipant = track.dataset.participant === participant.id;
        const cellKey = (cell: HTMLElement) => `${cell.closest(".lmx-dashboard-row")?.querySelector(".lmx-dashboard-category")?.className || ""}:${cell.dataset.day || ""}`;
        const previousCells = sameParticipant ? cellStates(track, ".lmx-category-day", cellKey) : new Map<string, string>();
        const previousBars = new Map<string, string>();
        if (sameParticipant) track.querySelectorAll<HTMLElement>(".lmx-habit-summary .lmx-dashboard-category").forEach(label => {
            const bar = label.querySelector<HTMLElement>(".lmx-dashboard-bar > span");
            if (bar) previousBars.set(label.className, bar.style.width);
        });
        track.dataset.participant = participant.id;

        track.innerHTML = `
            <details class="lmx-habit-history"${dashboardHistoryExpanded ? " open" : ""}>
                <summary class="lmx-dashboard-head" title="Toggle daily history">
                    <h2>Your habits</h2>
                    <span class="lmx-dashboard-period">${scoringWindowDays ? `Last ${scoringWindowDays} scored days` : "Reporting open"}</span>
                    <i class="fas fa-chevron-down" aria-hidden="true"></i>
                </summary>
                <div class="lmx-dashboard-scroll" tabindex="0" role="region" aria-label="Habit history">
                    <div class="lmx-dashboard-grid" role="table" aria-label="Sleep, exercise, nutrition, and vices over time" style="--lmx-dashboard-day-count: ${dayCount};">
                        <div class="lmx-dashboard-row lmx-dashboard-row-head" role="row">
                            <div class="lmx-dashboard-corner" role="columnheader" aria-label="Habit"></div>
                            <div class="lmx-dashboard-days" role="presentation">${dayHeaders}</div>
                        </div>
                        ${rows}
                    </div>
                </div>
            </details>
            <div class="lmx-habit-summary" role="list" aria-label="Habits over the last ${scoringWindowDays} days">
                ${summaries.map(summary => categoryDashboardLabel(summary, "listitem")).join("")}
            </div>`;

        const history = track.querySelector<HTMLDetailsElement>(".lmx-habit-history");
        history?.addEventListener("toggle", () => {
            dashboardHistoryExpanded = history.open;
            if (history.open) {
                scrollDashboardToLatestDay();
                playHistoryEntrance(history);
            }
        });
        // A saved (or rolled back) day lands in the history and the habit bars ease to their new share.
        animateChangedCells(track, ".lmx-category-day", cellKey, previousCells);
        track.querySelectorAll<HTMLElement>(".lmx-habit-summary .lmx-dashboard-category").forEach(label => {
            const bar = label.querySelector<HTMLElement>(".lmx-dashboard-bar > span");
            const from = previousBars.get(label.className);
            if (!bar || from === undefined || from === bar.style.width) return;
            lmxAnimate(bar, [{ width: from }, { width: bar.style.width }], { duration: 420, easing: LMX_EASE_STANDARD });
        });
    }

    function normalizeDashboardCells(row: LeaderboardRow | null | undefined, state: PublicState): DashboardCell[] {
        const byDay = new Map(((row && row.cells) || []).map(cell => [cell.challengeDay, cell]));
        return (state.days || []).map(day => {
            const cell = byDay.get(day.challengeDay) || {
                challengeDay: day.challengeDay,
                checkedIn: false,
                score: null,
                countsForScore: day.challengeDay !== 1,
                sleep: null,
                exercise: null,
                nutrition: null,
                vices: null
            };
            return { ...cell, date: day.date };
        });
    }

    function dashboardCategories(): DashboardCategory[] {
        return [
            { key: "sleep", label: "Sleep", icon: "fa-moon", tone: "sleep" },
            { key: "exercise", label: "Exercise", icon: "fa-dumbbell", tone: "exercise" },
            { key: "nutrition", label: "Nutrition", icon: "fa-bowl-food", tone: "nutrition" },
            { key: "vices", label: "Vices", icon: "fa-shield-halved", tone: "vices" }
        ];
    }

    function categorySummary(category: DashboardCategory, cells: DashboardCell[], scoredCells: DashboardCell[]): CategorySummary {
        const denominatorCells = scoredCells.length ? scoredCells : cells.filter(cell => cell.checkedIn);
        const total = denominatorCells.reduce((sum, cell) => sum + clampHabitValue(cell[category.key]), 0);
        const max = denominatorCells.length * 2;
        return {
            category,
            total,
            max,
            rate: max > 0 ? total / max : 0
        };
    }

    function categoryDashboardRow(summary: CategorySummary, cells: DashboardCell[], today: string, state: PublicState): string {
        const category = summary.category;
        const dayCells = cells.map(cell => categoryDayCell(category, cell, today, state)).join("");
        return `<div class="lmx-dashboard-row" role="row">
            ${categoryDashboardLabel(summary, "cell")}
            <div class="lmx-dashboard-days" role="cell" aria-label="${escAttr(`${category.label} by challenge day`)}">${dayCells}</div>
        </div>`;
    }

    function categoryDashboardLabel(summary: CategorySummary, role: "cell" | "listitem"): string {
        const category = summary.category;
        const width = summary.max > 0 ? Math.round(summary.rate * 100) : 0;
        return `<div class="lmx-dashboard-category ${escAttr(category.tone)}" role="${role}">
            <i class="fas ${escAttr(category.icon)}" aria-hidden="true"></i>
            <span>${esc(category.label)}</span>
            <strong>${summary.max > 0 ? `${summary.total}/${summary.max}` : "-"}</strong>
            <div class="lmx-dashboard-bar" aria-hidden="true"><span style="width:${width}%"></span></div>
        </div>`;
    }

    function categoryDayCell(category: DashboardCategory, cell: DashboardCell, today: string, state: PublicState): string {
        const classes = ["lmx-category-day" + reportingDayClasses(cell.challengeDay, state)];
        const reportingTitle = reportingDayTitle(cell.challengeDay, state);
        if (cell.date === today) classes.push("today");
        if (cell.countsForScore === false) classes.push("practice");
        if (!cell.checkedIn) {
            classes.push("empty");
            const status = reportingTitle ? "pending" : "no check-in";
            return `<span class="${classes.join(" ")}" data-day="${escAttr(cell.challengeDay)}" title="${escAttr(`${dayTitle(cell)}: ${status}${reportingTitle}`)}" aria-label="${escAttr(`${category.label} day ${cell.challengeDay}: ${status}${reportingTitle}`)}"></span>`;
        }

        const value = clampHabitValue(cell[category.key]);
        classes.push(value >= 2 ? "full" : value > 0 ? "partial" : "missed");
        return `<span class="${classes.join(" ")}" data-day="${escAttr(cell.challengeDay)}" title="${escAttr(`${dayTitle(cell)}: ${category.label} ${value}/2${reportingTitle}`)}" aria-label="${escAttr(`${category.label} day ${cell.challengeDay}: ${value} of 2${reportingTitle}`)}"></span>`;
    }

    function clampHabitValue(value: number | null): number {
        const number = Number(value);
        return Number.isFinite(number) ? Math.max(0, Math.min(2, number)) : 0;
    }

    function dayTitle(cell: DashboardCell): string {
        const date = cell.date ? ` · ${formatCheckInDate(cell.date)}` : "";
        const practice = cell.countsForScore === false ? " · practice" : "";
        return `Day ${cell.challengeDay}${date}${practice}`;
    }

    function renderPanels(state: Partial<PublicState>): void {
        const currentParticipantState = participantState;
        const hasParticipant = currentParticipantState !== null;
        const hasPublicState = !!state.phase;
        const isAccessLoading = accessLoading && !hasParticipant;
        const pendingCheckInDays = currentParticipantState ? getPendingCheckInDays(currentParticipantState) : [];
        const activeParticipantTab = currentParticipantState ? ensureParticipantTab(currentParticipantState) : null;
        const dashboardMode = hasParticipant || (hasPublicState && !isPreStartSignup(state));

        toggle("lmxTitlePanel", true);
        toggle("lmxAccessTabs", !hasParticipant && !isAccessLoading);
        toggle("lmxSignupPanel", !hasParticipant && !isAccessLoading && accessTab === "signup");
        toggle("lmxAccessLoadingPanel", isAccessLoading);
        toggle("lmxParticipantPanel", hasParticipant);
        toggle("lmxResendPanel", !hasParticipant && !isAccessLoading && accessTab === "signin");
        toggle("lmxNotesPanel", dashboardMode);
        toggle("lmxDiscussionJump", dashboardMode);
        toggle("lmxSignupIntro", !signupSubmitted);
        toggle("lmxSignupDonePanel", signupSubmitted);
        toggle("lmxHabitHeading", hasPublicState && !hasParticipant);
        toggle("lmxHabitGrid", hasPublicState && !hasParticipant);
        toggle("lmxQuestionPreview", hasPublicState && hasParticipant && pendingCheckInDays.length > 0);
        toggle("lmxTrack", hasParticipant && dashboardMode);
        toggle("lmxBoardSection", hasPublicState);
        toggle("lmxParticipantTabs", hasParticipant);
        toggle("lmxCheckinPanel", hasParticipant && activeParticipantTab === "checkin");
        toggle("lmxEditForm", hasParticipant && activeParticipantTab === "profile");
        toggle("lmxHomePanel", hasParticipant && activeParticipantTab === "home");
        renderParticipantTabs();
        if (!hasParticipant) {
            participantActiveTab = null;
            participantTabManual = false;
            participantNotice = null;
        }
        renderAccessTabs();
        if (!hasPublicState) {
            for (const id of ["lmxHeroStatus", "lmxHeroMode", "lmxHeroCopy", "lmxHeroHighlights", "lmxLifeStrip"])
                toggle(id, false);
        }
        const slackInvite = optionalElement("lmxSlackInviteLink", HTMLAnchorElement);
        if (slackInvite) {
            slackInvite.href = state.slackInviteUrl || "#";
            slackInvite.classList.toggle("lmx-hidden", !state.slackInviteUrl);
        }

        const slackRoom = optionalElement("lmxSlackRoomLink", HTMLAnchorElement);
        if (slackRoom) {
            slackRoom.href = state.slackRoomUrl || "#";
            slackRoom.classList.toggle("lmx-hidden", !state.slackRoomUrl);
        }
    }

    function renderAccessLoading() {
        toggle("lmxAccessTabs", false);
        toggle("lmxSignupPanel", false);
        toggle("lmxResendPanel", false);
        toggle("lmxParticipantPanel", false);
        toggle("lmxAccessLoadingPanel", true);
    }

    function wireCheckInDialog(): void {
        const panel = requiredElement("lmxParticipantPanel", HTMLElement);
        const closeButton = requiredButton("lmxCheckinDialogClose");
        const backdrop = requiredElement("lmxCheckinDialogBackdrop", HTMLElement);

        closeButton.addEventListener("click", () => closeCheckInDialog(true));
        backdrop.addEventListener("click", () => closeCheckInDialog(true));
        panel.addEventListener("keydown", event => {
            if (event.defaultPrevented || !panel.classList.contains("lmx-checkin-dialog-panel")) return;
            if (event.key === "Escape") {
                event.preventDefault();
                closeCheckInDialog(true);
                return;
            }
            wrapDialogTab(event);
        });
    }

    function syncCheckInDialog(): void {
        if (activeQuote) return;
        const correctingAdviceScore = getAdviceCheckInBeingCorrected() !== null;
        if (participantState?.pendingAdvicePrompt && !correctingAdviceScore) { closeCheckInDialog(false, false); return; }
        const currentParticipantState = participantState;
        const shouldOpen = !!currentParticipantState
            && !checkInDialogDismissed
            && (correctingAdviceScore || getPendingCheckInDays(currentParticipantState).length > 0)
            && ensureParticipantTab(currentParticipantState) === "checkin";

        if (shouldOpen) {
            const profile = document.getElementById("detailsModal");
            if (profile?.getClientRects().length) {
                profile.addEventListener("athlete-dialog-closed", syncCheckInDialog, { once: true });
                return;
            }
            openCheckInDialog();
        } else {
            closeCheckInDialog(false, false);
        }
    }

    // Measure only the space between the heading and Save. In a short dialog
    // even half the viewport can be too tall to see both ends of the editor.
    const checkInFieldsResize = new ResizeObserver(entries => {
        const fields = entries[0]?.target.closest<HTMLElement>(".lmx-checkin-fields");
        if (!fields?.isConnected) return;
        // The garden adds scrollable padding at the tall breakpoint. Its
        // appearance must not resize the list under a press as the keyboard closes.
        const height = entries.find(entry => entry.target === fields)?.borderBoxSize[0]?.blockSize;
        if (height) {
            fields.style.setProperty("--lmx-fields-height", height + "px");
        }
        // A new line can grow the note without changing the surrounding panel.
        if (fields.contains(document.activeElement)) {
            requestAnimationFrame(() => {
                if (!fields.contains(document.activeElement)) return;
                if (document.activeElement?.hasAttribute("aria-activedescendant")) refitInlineSuggestions();
                else window.lwcKeepPanelFocusVisible?.(fields);
            });
        }
    });

    function observeCheckInFields(panel: HTMLElement): void {
        const fields = panel.querySelector(".lmx-checkin-fields");
        if (!fields) return;
        checkInFieldsResize.observe(fields, { box: "border-box" });
        const note = fields.querySelector("textarea");
        if (note) checkInFieldsResize.observe(note);
    }

    function fitCheckInViewport(): void {
        const panel = document.getElementById("lmxParticipantPanel");
        if (panel) window.lwcFitSheetViewport?.(panel);
    }

    // Focus can move during a temporary expansion that the fields observer
    // never sees. The suggestion picker handles its own highlighted option.
    function keepCheckInFocusVisible(): void {
        const active = document.activeElement;
        if (active?.hasAttribute("aria-activedescendant")) return;
        const fields = active?.closest<HTMLElement>(".lmx-checkin-fields");
        if (fields) window.lwcKeepPanelFocusVisible?.(fields);
    }

    function openCheckInDialog(): void {
        const panel = requiredElement("lmxParticipantPanel", HTMLElement);
        if (panel.classList.contains("lmx-checkin-dialog-panel")) return;

        const backdrop = requiredElement("lmxCheckinDialogBackdrop", HTMLElement);
        const closeButton = requiredButton("lmxCheckinDialogClose");
        const parent = panel.parentNode;
        if (!parent) return;

        checkInDialogHome = { parent, nextSibling: panel.nextSibling };
        checkInDialogReturnFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
        document.body.appendChild(panel);
        panel.classList.add("lmx-checkin-dialog-panel");
        fitCheckInViewport();
        window.addEventListener("resize", keepCheckInFocusVisible);
        window.visualViewport?.addEventListener("resize", fitCheckInViewport);
        window.visualViewport?.addEventListener("scroll", fitCheckInViewport);
        observeCheckInFields(panel);
        panel.setAttribute("role", "dialog");
        panel.setAttribute("aria-modal", "true");
        panel.setAttribute("aria-label", "Daily check-in");
        closeButton.hidden = false;
        backdrop.hidden = false;
        document.documentElement.classList.add("lmx-checkin-dialog-open");
        document.body.classList.add("lmx-checkin-dialog-open");
        setCheckInDialogPageInert(panel, backdrop, true);
        panel.scrollTop = 0;
        closeButton.focus({ preventScroll: true });
        playGarden(panel, "open");
    }

    function closeCheckInDialog(dismissed: boolean, restoreFocus = true): void {
        if (dismissed) checkInDialogDismissed = true;

        const panel = document.getElementById("lmxParticipantPanel");
        const backdrop = document.getElementById("lmxCheckinDialogBackdrop");
        const wasOpen = !!panel?.classList.contains("lmx-checkin-dialog-panel");
        if (!panel || !wasOpen) return;
        window.removeEventListener("resize", keepCheckInFocusVisible);
        window.visualViewport?.removeEventListener("resize", fitCheckInViewport);
        window.visualViewport?.removeEventListener("scroll", fitCheckInViewport);
        checkInFieldsResize.disconnect();
        const returnToStory = dismissed && getAdviceCheckInBeingCorrected() !== null;
        if (returnToStory) adviceCheckInEditing = null;

        panel.classList.remove("lmx-checkin-dialog-panel");
        panel.removeAttribute("role");
        panel.removeAttribute("aria-modal");
        panel.removeAttribute("aria-label");
        const closeButton = optionalElement("lmxCheckinDialogClose", HTMLButtonElement);
        if (closeButton) closeButton.hidden = true;
        if (backdrop) backdrop.hidden = true;
        document.documentElement.classList.remove("lmx-checkin-dialog-open");
        document.body.classList.remove("lmx-checkin-dialog-open");

        const home = checkInDialogHome;
        if (home) {
            const nextSibling = home.nextSibling?.parentNode === home.parent ? home.nextSibling : null;
            home.parent.insertBefore(panel, nextSibling);
        }
        checkInDialogHome = null;
        setCheckInDialogPageInert(panel, backdrop, false);

        const returnFocus = checkInDialogReturnFocus;
        checkInDialogReturnFocus = null;
        if (returnToStory) renderAll();
        if (restoreFocus && returnFocus?.isConnected) returnFocus.focus({ preventScroll: true });
    }

    function setCheckInDialogPageInert(panel: HTMLElement, backdrop: HTMLElement | null, inert: boolean): void {
        if (inert) {
            if (checkInDialogInertStates.length) return;
            checkInDialogInertStates = Array.from(document.body.children)
                .filter((element): element is HTMLElement => element instanceof HTMLElement && element !== panel && element !== backdrop
                    && !element.matches('dialog.lwc-viewer'))
                .map(element => ({ element, inert: element.inert }));
            checkInDialogInertStates.forEach(state => {
                state.element.inert = true;
            });
            return;
        }

        checkInDialogInertStates.forEach(state => {
            state.element.inert = state.inert;
        });
        checkInDialogInertStates = [];
    }

    function renderParticipant(state: ParticipantState): void {
        const participant = state.participant;
        renderParticipantNotice();

        renderProfileIdentity(participant);
        renderProfileTimeZoneControls();
        renderProfilePictureControls(participant);
        const correctingAdviceCheckIn = getAdviceCheckInBeingCorrected();
        renderCheckIns(correctingAdviceCheckIn ? [correctingAdviceCheckIn] : state.eligibleDays || []);
        renderNotes(participantDiscussionThreads(state), true);
        renderParticipantTabs();
    }

    function renderParticipantNotice() {
        const notice = document.getElementById("lmxParticipantNotice");
        if (!notice) return;

        const currentNotice = participantNotice;
        const visible = !!(currentNotice?.message && participantState);
        notice.textContent = visible ? currentNotice?.message ?? "" : "";
        notice.classList.toggle("lmx-hidden", !visible);
        notice.classList.toggle("error", visible && !!currentNotice?.isError);
        notice.classList.toggle("success", visible && !currentNotice?.isError);
    }

    function ensureParticipantTab(state: ParticipantState): ParticipantTab {
        const fallback = getDefaultParticipantTab(state);
        if (!participantActiveTab || !PARTICIPANT_TABS.includes(participantActiveTab)) {
            participantActiveTab = fallback;
            participantTabManual = false;
            return participantActiveTab;
        }

        if (isParticipantTabLocked(participantActiveTab, state)) {
            participantActiveTab = fallback;
            participantTabManual = false;
            return participantActiveTab;
        }

        if (!participantTabManual && participantActiveTab !== fallback) {
            participantActiveTab = fallback;
        }

        return participantActiveTab;
    }

    function getDefaultParticipantTab(state: ParticipantState): ParticipantTab {
        return getPendingCheckInDays(state).length ? "checkin" : "home";
    }

    function renderAccessTabs() {
        [
            { tab: "signup", buttonId: "lmxSignupTab", panelId: "lmxSignupPanel" },
            { tab: "signin", buttonId: "lmxSigninTab", panelId: "lmxResendPanel" }
        ].forEach(item => {
            const isActive = accessTab === item.tab;
            const button = document.getElementById(item.buttonId);
            const panel = document.getElementById(item.panelId);
            if (button) {
                button.setAttribute("aria-selected", isActive ? "true" : "false");
                button.setAttribute("tabindex", isActive ? "0" : "-1");
            }
            if (panel) {
                const hidden = panel.classList.contains("lmx-hidden") || !isActive;
                panel.toggleAttribute("hidden", hidden);
            }
        });
    }

    function tabForKey<T extends string>(event: KeyboardEvent, tabs: readonly T[], current: T): T | undefined {
        if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        const currentIndex = tabs.indexOf(current);
        if (currentIndex < 0) return;

        let nextIndex = currentIndex;
        if (event.key === "ArrowRight" || event.key === "ArrowDown") {
            nextIndex = (currentIndex + 1) % tabs.length;
        } else if (event.key === "ArrowLeft" || event.key === "ArrowUp") {
            nextIndex = (currentIndex - 1 + tabs.length) % tabs.length;
        } else if (event.key === "Home") {
            nextIndex = 0;
        } else if (event.key === "End") {
            nextIndex = tabs.length - 1;
        } else {
            return;
        }

        event.preventDefault();
        return tabs[nextIndex];
    }

    function handleAccessTabKeydown(event: KeyboardEvent, button: HTMLButtonElement): void {
        const requestedTab = button.dataset.lmxAccessTab;
        if (requestedTab !== "signup" && requestedTab !== "signin") return;
        const nextTab = tabForKey(event, ["signup", "signin"], requestedTab);
        if (!nextTab) return;
        setAccessTab(nextTab);
        document.querySelector<HTMLElement>(`[data-lmx-access-tab="${accessTab}"]`)?.focus();
    }

    function setParticipantTab(tab: string | undefined, manual: boolean): void {
        if (!isParticipantTab(tab) || !participantState) return;
        if (isParticipantTabLocked(tab, participantState)) return;
        participantActiveTab = tab;
        participantTabManual = !!manual;
        // Changing panels doesn't change the check-in draft or discussion.
        renderParticipantTabs();
        if (tab === "checkin") scrollParticipantPanelIntoView();
    }

    function scrollParticipantPanelIntoView(): void {
        document.getElementById("lmxParticipantPanel")?.scrollIntoView({
            behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth",
            block: "nearest"
        });
    }

    function renderParticipantTabs() {
        const currentParticipantState = participantState;
        const activeTab = currentParticipantState && ensureParticipantTab(currentParticipantState);
        toggle("lmxParticipantTools", activeTab === "home");
        if (!currentParticipantState) return;
        PARTICIPANT_TABS.forEach(tab => {
            const button = document.querySelector<HTMLButtonElement>(`[data-lmx-tab="${tab}"]`);
            const panel = getParticipantTabPanel(tab);
            const isActive = tab === activeTab;
            const locked = isParticipantTabLocked(tab, currentParticipantState);
            if (button) {
                button.setAttribute("aria-selected", isActive ? "true" : "false");
                button.setAttribute("tabindex", locked ? "-1" : (isActive ? "0" : "-1"));
                button.toggleAttribute("disabled", locked);
                button.setAttribute("aria-disabled", locked ? "true" : "false");
                button.title = locked ? "Save the due check-in first." : "";
                button.hidden = false;
            }
            if (panel) {
                panel.classList.toggle("lmx-hidden", !isActive);
                panel.toggleAttribute("hidden", !isActive);
            }
        });
    }

    function getParticipantTabPanel(tab: ParticipantTab): HTMLElement | null {
        if (tab === "checkin") return document.getElementById("lmxCheckinPanel");
        if (tab === "profile") return document.getElementById("lmxEditForm");
        if (tab === "home") return document.getElementById("lmxHomePanel");
        return null;
    }

    function handleParticipantTabKeydown(event: KeyboardEvent, button: HTMLButtonElement): void {
        const currentParticipantState = participantState;
        if (!currentParticipantState) return;

        const availableTabs = PARTICIPANT_TABS.filter(tab => !isParticipantTabLocked(tab, currentParticipantState));
        const requestedTab = button.dataset.lmxTab;
        if (!isParticipantTab(requestedTab)) return;
        const nextTab = tabForKey(event, availableTabs, requestedTab);
        if (!nextTab) return;
        setParticipantTab(nextTab, true);
        document.querySelector<HTMLElement>(`[data-lmx-tab="${nextTab}"]`)?.focus();
    }

    function isParticipantTabLocked(tab: ParticipantTab, state: ParticipantState): boolean {
        return tab !== "checkin" && getPendingCheckInDays(state).length > 0;
    }


    function renderProfileIdentity(participant: ParticipantSummary): void {
        const container = document.getElementById("lmxProfileIdentity");
        if (!container) return;

        const linkedAthlete = !!(participant.athleteSlug || participant.athleteUrl);
        const name = participant.displayName || "Participant";
        const badge = linkedAthlete ? "Longevity athlete" : "Challenge username";
        const identity = participant.athleteUrl
            ? `<a href="${escAttr(participant.athleteUrl)}">${esc(name)}</a>`
            : `<strong>${esc(name)}</strong>`;
        container.innerHTML = `
            <i class="fas ${linkedAthlete ? "fa-ranking-star" : "fa-user"}" aria-hidden="true"></i>
            <span>${identity}<em>${esc(badge)}</em></span>`;
    }

    function renderProfilePictureControls(participant: ParticipantSummary): void {
        const field = document.getElementById("lmxProfilePictureField");
        const preview = document.getElementById("lmxProfilePicturePreview");
        const image = optionalElement("lmxProfilePictureImage", HTMLImageElement);
        if (!field || !preview || !image) return;

        const canUpload = !(participant.athleteSlug || participant.athleteUrl);
        field.classList.toggle("lmx-hidden", !canUpload);
        if (!canUpload) return;

        const draft = profilePictureDraft;
        const uploading = !!draft?.uploading;
        const button = requiredButton("lmxProfilePictureButton");
        const another = requiredButton("lmxChooseProfilePictureButton");
        const filename = requiredElement("lmxProfilePictureFilename", HTMLElement);
        filename.textContent = draft?.file.name || "";
        filename.hidden = !draft;
        another.hidden = !draft;
        button.classList.toggle("secondary", !draft);
        button.innerHTML = uploading
            ? '<i class="fas fa-spinner fa-spin" aria-hidden="true"></i>Uploading…'
            : draft ? '<i class="fas fa-rotate-right" aria-hidden="true"></i>Retry upload'
            : '<i class="fas fa-image" aria-hidden="true"></i>Upload profile picture';
        // Keep keyboard focus on the action while its request is in progress.
        for (const action of [button, another]) action.setAttribute("aria-disabled", String(uploading));
        field.setAttribute("aria-busy", String(uploading));
        requiredInput("lmxProfilePictureInput").disabled = uploading;
        setStatus("lmxProfilePictureStatus", draft?.error || "", !!draft?.error);

        const profileImage = String(participant.profileImageUrl || "").trim();
        const selectedImage = draft?.previewUrl;
        const source = selectedImage || profileImage || ATHLETE_PLACEHOLDER_IMAGE;
        preview.classList.toggle("placeholder", !selectedImage && !profileImage);
        preview.setAttribute("aria-hidden", selectedImage || profileImage ? "false" : "true");
        image.alt = selectedImage ? "Selected profile picture" : profileImage ? `${participant.displayName || "Participant"} profile picture` : "";
        image.onerror = selectedImage && draft ? () => {
            if (profilePictureDraft !== draft || draft.previewUrl !== image.getAttribute("src")) return;
            URL.revokeObjectURL(selectedImage);
            draft.previewUrl = null;
            renderProfilePictureControls(participantState?.participant || participant);
        } : null;
        if (image.getAttribute("src") !== source) image.src = source;
    }

    function boardRowDays(row: LeaderboardRow, visibleDays: DaySummary[], state: PublicState): { cells: string; quiet: boolean } {
        const cellsByDay = new Map((row.cells || []).map(cell => [cell.challengeDay, cell]));
        const checkedIn = (index: number): boolean => {
            const day = visibleDays[index];
            return !!day && !!cellsByDay.get(day.challengeDay)?.checkedIn;
        };
        // A run of check-ins stops where the open days start, and each open day stands alone.
        const joined = (index: number, other: number): boolean => checkedIn(other)
            && [index, other].every(i => !reportingDayClasses(visibleDays[i]?.challengeDay ?? 0, state));
        const cells = visibleDays.map((day, dayIndex) => {
            const cell = cellsByDay.get(day.challengeDay);
            const reportingTitle = reportingDayTitle(day.challengeDay, state);
            const divider = reportingTitle && (dayIndex === 0 || day.challengeDay === (state.scoringWindow?.endDay ?? 0) + 1)
                ? `<div class="lmx-open-divider" aria-hidden="true"><i class="fas fa-clock"></i><span>Open</span></div>` : "";
            if (!cell || !cell.checkedIn) {
                const title = `Day ${day.challengeDay}${reportingTitle ? ": pending" + reportingTitle : ": no check-in"}`;
                return `${divider}<div class="lmx-cell empty${boardDayClasses(day.challengeDay, state)}" data-day="${escAttr(day.challengeDay)}" title="${escAttr(title)}" aria-label="${escAttr(title)}"></div>`;
            }
            const dayClasses = boardDayClasses(day.challengeDay, state)
                + (joined(dayIndex, dayIndex - 1) ? "" : " lmx-run-start") + (joined(dayIndex, dayIndex + 1) ? "" : " lmx-run-end");
            if (cell.countsForScore === false) {
                return divider + practiceDayCellHtml(cell, state, dayClasses);
            }
            return divider + scoredDayCellHtml(cell, state, dayClasses);
        }).join("");
        return { cells, quiet: !visibleDays.some(day => cellsByDay.get(day.challengeDay)?.checkedIn) };
    }

    function boardRowHtml(row: LeaderboardRow, next: LeaderboardRow | undefined, visibleDays: DaySummary[], state: PublicState): string {
        const name = row.athleteUrl
            ? `<a href="${escAttr(row.athleteUrl)}">${esc(row.displayName)}</a>`
            : `<span>${esc(row.displayName)}</span>`;
        // Resting rows sit outside the race, so they carry no rank.
        const participant = participantNameHtml(row, name, row.challengeInactive ? 0 : leaderboardRank(state, row));
        const { cells, quiet } = boardRowDays(row, visibleDays, state);
        const quietClass = quiet ? " lmx-board-row--quiet" : "";
        const fullMarks = row.hasFullMarks
            ? '<svg class="lmx-full-marks-icon" viewBox="0 0 20 20" role="img" aria-label="Full marks for the 14-day scoring window"><title>Full marks for the 14-day scoring window, including the forgiveness allowance</title><circle cx="10" cy="10" r="8"></circle><path d="m6 10 3 3 5-6"></path></svg>'
            : "";
        const fullMarksClass = row.hasFullMarks ? " lmx-full-marks" : "";
        const groupEndClass = row.hasFullMarks && !next?.hasFullMarks ? " lmx-full-marks-end" : "";
        const selfClass = row.participantId === participantState?.participant.id ? " lmx-board-row--self" : "";
        return `<div class="lmx-board-row${row.challengeInactive ? " inactive" : ""}${fullMarksClass}${groupEndClass}${selfClass}${quietClass}" role="row" data-participant-id="${escAttr(row.participantId)}" data-score="${escAttr(row.totalPoints)}">
            <div class="lmx-name" role="cell">${participant}</div>
            <div class="lmx-number" role="cell" data-label="Score"><span class="lmx-score-value">${row.totalPoints}${fullMarks}</span></div>
            <div class="lmx-cell-strip" role="cell" aria-label="Daily scores">${cells}</div>
        </div>`;
    }

    function toggleRestingRows(state: PublicState): void {
        const board = requiredElement("lmxBoard", HTMLElement);
        const cursor = document.getElementById("lmxDayCursor");
        const { active, inactive } = splitLeaderboardRows(state);
        if (!cursor || !active.length) {
            renderBoard(state);
            return;
        }
        updateInactiveToggle(state);
        if (!showInactiveLeaderboard) {
            restingBoardRows = document.createDocumentFragment();
            restingBoardRows.append(...board.querySelectorAll(".lmx-board-row.inactive"));
        } else if (restingBoardRows) {
            cursor.before(restingBoardRows);
            restingBoardRows = null;
        } else {
            const { days } = leaderboardDayWindow(state);
            cursor.insertAdjacentHTML("beforebegin", inactive.map((row, i) => boardRowHtml(row, inactive[i + 1], days, state)).join(""));
            animateNewBoardRows(board.querySelectorAll<HTMLElement>(".lmx-board-row.inactive"));
        }
    }

    function renderBoard(state: PublicState, dayChange?: "older" | "newer" | "resize"): void {
        // Detached resting rows belong to the previous data and date window.
        restingBoardRows = null;
        const board = requiredElement("lmxBoard", HTMLElement);
        const leaderboardRows = splitLeaderboardRows(state);
        const boardWrap = board.closest(".lmx-board-wrap");
        const wasEmpty = boardWrap?.classList.contains("lmx-board-wrap--empty") ?? false;
        const isEmpty = leaderboardRows.visible.length === 0;
        // Apply the same empty layout to both the signup roster and scored board.
        boardWrap?.classList.toggle("lmx-board-wrap--empty", isEmpty);
        if (wasEmpty && !isEmpty) {
            // Collapsing the board clamps scrollLeft to zero, losing any prior
            // manual position. Restored history should open at the latest day.
            const scroller = board.closest(".lmx-board-scroll");
            if (scroller) autoScrollPositions.delete(scroller);
            scrollBoardToLatestDay();
        }
        const dayWindow = leaderboardDayWindow(state);
        updateLeaderboardPager(dayWindow, isPreStartSignup(state) ? undefined : state.scoringWindow?.endDay);
        if (isPreStartSignup(state)) {
            renderRosterBoard(board, state, dayWindow.days, !!dayChange && !isEmpty);
            return;
        }

        board.className = "lmx-board";
        const visibleDays = dayWindow.days;
        const dayCount = visibleDays.length;
        setBoardDayColumns(board, dayCount, visibleDays.filter(day => isInScoringWindow(day.challengeDay, state) || reportingDayClasses(day.challengeDay, state)).length);
        const dayHeaders = visibleDays.map(day => `<div class="lmx-cell${boardDayClasses(day.challengeDay, state)}" data-column="${escAttr(day.challengeDay)}" title="${escAttr(`Day ${day.challengeDay}${reportingDayTitle(day.challengeDay, state)}`)}">${day.challengeDay}</div>`).join("");
        if (dayChange && !isEmpty) {
            // Paging and switching layouts only change the day strips. Keep the linked names and focus.
            const motion = dayChange === "resize" ? "" : ` lmx-page-${dayChange}`;
            const rowsById = new Map(leaderboardRows.visible.map(row => [row.participantId, row]));
            const header = board.querySelector(".lmx-header-days");
            if (header) header.innerHTML = dayHeaders;
            for (const row of board.querySelectorAll<HTMLElement>(".lmx-board-row[data-participant-id]")) {
                const participant = rowsById.get(row.dataset.participantId || "");
                const strip = row.querySelector(".lmx-cell-strip");
                if (!participant || !strip) continue;
                const { cells, quiet } = boardRowDays(participant, visibleDays, state);
                row.classList.toggle("lmx-board-row--quiet", quiet);
                strip.outerHTML = `<div class="lmx-cell-strip${motion}" role="cell" aria-label="Daily scores">${cells}</div>`;
            }
            return;
        }
        updateInactiveToggle(state);
        setBoardKeysEnabled(!isEmpty);
        const rows = leaderboardRows.visible.map((row, index, all) => boardRowHtml(row, all[index + 1], visibleDays, state)).join("");

        const before = measureBoardRows(board);
        board.innerHTML = `<div class="lmx-board-row header" role="row">
            <div class="lmx-name lmx-sticky-heading" role="columnheader">Participant</div>
            <div class="lmx-number lmx-sticky-heading" role="columnheader">Score</div>
            <div class="lmx-cell-strip lmx-header-days" role="presentation">${dayHeaders}</div>
        </div>${rows || emptyBoardRow(visibleDays, leaderboardRows.inactive)}<div id="lmxDayCursor" class="lmx-day-cursor" aria-hidden="true"></div>`;
        animateBoardRows(board, before);
    }

    interface BoardRowSnapshot { top: number; score: string; cells: Map<string, string>; }

    function measureBoardRows(board: HTMLElement): Map<string, BoardRowSnapshot> {
        const rows = new Map<string, BoardRowSnapshot>();
        if (!lmxMotionAllowed() || !board.getClientRects().length) return rows;
        const origin = board.getBoundingClientRect().top;
        board.querySelectorAll<HTMLElement>(".lmx-board-row[data-participant-id]").forEach(row => {
            rows.set(row.dataset.participantId || "", {
                top: row.getBoundingClientRect().top - origin,
                score: row.dataset.score || "",
                cells: cellStates(row, ".lmx-cell[data-day]", cell => cell.dataset.day || "")
            });
        });
        return rows;
    }

    function animateNewBoardRows(rows: Iterable<HTMLElement>): void {
        const newcomers = Array.from(rows);
        if (!newcomers.length || !lmxMotionAllowed()) return;
        // Resolve the shared curve once before starting any row animation.
        const easing = getComputedStyle(document.documentElement).getPropertyValue("--lwc-ease-enter").trim() || LMX_EASE_ENTER;
        const frames = [{ opacity: 0, transform: "translateY(8px)", easing }, { transform: "none" }];
        newcomers.forEach((row, index) => lmxAnimate(row, frames,
            { duration: 240, delay: Math.min(index, 10) * 18, fill: "backwards" }));
    }

    /** Standings glide to their new order; changed scores and days pop, and newcomers fade in. */
    function animateBoardRows(board: HTMLElement, before: Map<string, BoardRowSnapshot>): void {
        if (!before.size || !lmxMotionAllowed()) return;
        const origin = board.getBoundingClientRect().top;
        const newcomers: HTMLElement[] = [];
        board.querySelectorAll<HTMLElement>(".lmx-board-row[data-participant-id]").forEach(row => {
            const previous = before.get(row.dataset.participantId || "");
            if (!previous) {
                newcomers.push(row);
                return;
            }
            const shift = previous.top - (row.getBoundingClientRect().top - origin);
            if (Math.abs(shift) > 1) {
                row.dataset.lmxMoving = shift > 0 ? "up" : "down";
                lmxAnimate(row, [{ transform: `translateY(${shift}px)` }, { transform: "none" }],
                    { duration: 260, easing: LMX_EASE_STANDARD });
                window.setTimeout(() => { delete row.dataset.lmxMoving; }, 300);
            }
            if (previous.score !== (row.dataset.score || "")) {
                const score = row.querySelector(".lmx-score-value");
                if (score) lmxAnimate(score, [
                    { transform: `translateY(${Number(row.dataset.score) > Number(previous.score) ? "0.5em" : "-0.5em"})`, opacity: 0.2 },
                    { transform: "none", opacity: 1 }
                ], { duration: 280, easing: LMX_EASE_ENTER });
            }
            animateChangedCells(row, ".lmx-cell[data-day]", cell => cell.dataset.day || "", previous.cells);
        });
        animateNewBoardRows(newcomers);
    }

    function practiceDayCellHtml(cell: DayCell, state: PublicState, dayClasses: string): string {
        const breakdown = habitBreakdown(cell);
        const title = practiceCellTitle(cell, breakdown) + reportingDayTitle(cell.challengeDay, state);
        if (!breakdown.length) {
            return `<div class="lmx-cell practice${dayClasses}" data-day="${escAttr(cell.challengeDay)}" title="${escAttr(title)}" aria-label="${escAttr(title)}"><i class="fa fa-rocket" aria-hidden="true"></i></div>`;
        }

        const marks = breakdown.map(item => `<span class="${habitMarkClass(item.value)}" data-key="${item.key}" title="${escAttr(`${item.label} ${item.value}/2`)}" aria-hidden="true">${esc(item.short)}</span>`).join("");
        return `<div class="lmx-cell lmx-cell-breakdown practice${dayClasses}" data-day="${escAttr(cell.challengeDay)}" title="${escAttr(title)}" aria-label="${escAttr(title)}">
            <span class="lmx-cell-score"><i class="fa fa-rocket" aria-hidden="true"></i></span>
            <span class="lmx-habit-marks">${marks}</span>
        </div>`;
    }

    function scoredDayCellHtml(cell: DayCell, state: PublicState, dayClasses: string): string {
        const score = typeof cell.score === "number" ? cell.score : 0;
        const breakdown = habitBreakdown(cell);
        const title = habitCellTitle(cell, score, breakdown) + reportingDayTitle(cell.challengeDay, state);
        if (!breakdown.length) {
            const scoreClass = score >= 8 ? "score-high" : score >= 4 ? "score-mid" : "score-low";
            return `<div class="lmx-cell ${scoreClass}${dayClasses}" data-day="${escAttr(cell.challengeDay)}" title="${escAttr(title)}" aria-label="${escAttr(title)}">${score}</div>`;
        }

        const rawScore = breakdown.reduce((sum, item) => sum + item.value, 0);
        const scoreClass = rawScore >= 6 ? "score-high" : rawScore >= 3 ? "score-mid" : "score-low";
        const marks = breakdown.map(item => `<span class="${habitMarkClass(item.value)}" data-key="${item.key}" title="${escAttr(`${item.label} ${item.value}/2`)}" aria-hidden="true">${esc(item.short)}</span>`).join("");
        // An optimistic day has no server score yet; its habits show while the score is on its way.
        const pending = typeof cell.score !== "number";
        const cellTitle = pending ? `Day ${cell.challengeDay}: saving; ${breakdown.map(item => `${item.label} ${item.value}/2`).join(", ")}${reportingDayTitle(cell.challengeDay, state)}` : title;
        return `<div class="lmx-cell lmx-cell-breakdown ${scoreClass}${dayClasses}" data-day="${escAttr(cell.challengeDay)}"${pending ? ' data-score-pending="true"' : ""} title="${escAttr(cellTitle)}" aria-label="${escAttr(cellTitle)}">
            <span class="lmx-cell-score">${pending ? "" : score}</span>
            <span class="lmx-habit-marks">${marks}</span>
        </div>`;
    }

    function habitBreakdown(cell: DayCell): HabitBreakdownItem[] {
        const habits: ReadonlyArray<Omit<HabitBreakdownItem, "value">> = [
            { key: "sleep", label: "Sleep", short: "S" },
            { key: "exercise", label: "Exercise", short: "E" },
            { key: "nutrition", label: "Nutrition", short: "N" },
            { key: "vices", label: "Vices", short: "V" }
        ];
        const values = habits.map(habit => {
            const value = Number(cell[habit.key]);
            return Number.isFinite(value)
                ? { ...habit, value: Math.max(0, Math.min(2, value)) }
                : null;
        });

        return values.every(Boolean)
            ? values.filter((value): value is HabitBreakdownItem => value !== null)
            : [];
    }

    function habitCellTitle(cell: DayCell, score: number, breakdown: HabitBreakdownItem[]): string {
        if (!breakdown.length) return `Day ${cell.challengeDay}: ${score}`;

        const pieces = breakdown.map(item => `${item.label} ${item.value}/2`);
        const missed = breakdown.filter(item => item.value < 2).map(item => item.label.toLowerCase());
        const missedText = missed.length ? `. Missing: ${missed.join(", ")}` : ". Full day";
        return `Day ${cell.challengeDay}: ${score} points. ${pieces.join(", ")}${missedText}`;
    }

    function practiceCellTitle(cell: DayCell, breakdown: HabitBreakdownItem[]): string {
        if (!breakdown.length) return `Day ${cell.challengeDay}: practice check-in`;

        const pieces = breakdown.map(item => `${item.label} ${item.value}/2`);
        const missed = breakdown.filter(item => item.value < 2).map(item => item.label.toLowerCase());
        const missedText = missed.length ? `. Missing: ${missed.join(", ")}` : ". Full practice day";
        return `Day ${cell.challengeDay}: practice check-in. ${pieces.join(", ")}${missedText}`;
    }

    function habitMarkClass(value: number): string {
        if (value >= 2) return "lmx-habit-mark full";
        if (value > 0) return "lmx-habit-mark partial";
        return "lmx-habit-mark missed";
    }

    function renderRosterBoard(board: HTMLElement, state: PublicState, visibleDays: DaySummary[], daysOnly: boolean): void {
        board.className = "lmx-board roster";
        const dayCount = visibleDays.length;
        setBoardDayColumns(board, dayCount, dayCount);
        updateInactiveToggle(state);
        setBoardKeysEnabled(false);
        const dayHeaders = visibleDays.map(day => `<div class="lmx-cell">${day.challengeDay}</div>`).join("");
        const cells = visibleDays.map(day => `<div class="lmx-cell empty" data-day="${escAttr(day.challengeDay)}" title="Day ${day.challengeDay}"></div>`).join("");
        if (daysOnly) {
            for (const strip of board.querySelectorAll(".lmx-cell-strip")) {
                strip.innerHTML = strip.classList.contains("lmx-header-days") ? dayHeaders : cells;
            }
            return;
        }
        const leaderboardRows = splitLeaderboardRows(state);
        const rows = leaderboardRows.visible.map(row => {
            const name = row.athleteUrl
                ? `<a href="${escAttr(row.athleteUrl)}">${esc(row.displayName)}</a>`
                : `<span>${esc(row.displayName)}</span>`;
            const participant = participantNameHtml(row, name, row.challengeInactive ? 0 : leaderboardRank(state, row));
            return `<div class="lmx-board-row lmx-roster-row${row.challengeInactive ? " inactive" : ""}" role="row">
                <div class="lmx-name" role="cell">${participant}</div>
                <div class="lmx-cell-strip" role="cell" aria-label="Challenge days">${cells}</div>
            </div>`;
        }).join("");

        board.innerHTML = `<div class="lmx-board-row lmx-roster-row header" role="row">
            <div class="lmx-name lmx-sticky-heading" role="columnheader">Participant</div>
            <div class="lmx-cell-strip lmx-header-days" role="presentation">${dayHeaders}</div>
        </div>${rows || emptyRosterRow(visibleDays, leaderboardRows.inactive)}`;
    }

    function leaderboardDayWindow(state: PublicState): LeaderboardDayWindow {
        const configuredDays = state.days || [];
        const availableDays = configuredDays.length
            ? configuredDays
            : Array.from({ length: Math.max(1, Math.trunc(Number(state.durationDays) || LEADERBOARD_SCORING_WINDOW_DAYS)) }, (_, index) => ({
                challengeDay: index + 1,
                date: ""
            }));
        const latestCheckInDay = (state.leaderboard || []).reduce((latest, row) =>
            (row.cells || []).reduce((lastDay, cell) => cell.checkedIn ? Math.max(lastDay, cell.challengeDay) : lastDay, latest), 0);
        const lastVisibleDay = Math.max(state.scoringWindow?.endDay ?? 0, latestCheckInDay);
        const scoringEnd = isPreStartSignup(state) ? undefined : state.scoringWindow?.endDay;
        const allDays = scoringEnd !== undefined
            ? availableDays.filter(day => day.challengeDay <= lastVisibleDay)
            : availableDays;
        const mobile = mobileLeaderboardMedia?.matches ?? window.matchMedia(MOBILE_LEADERBOARD_QUERY).matches;
        // Open submissions follow the latest fortnight without displacing any closed day.
        const closedCount = mobile && scoringEnd !== undefined
            ? allDays.filter(day => day.challengeDay <= scoringEnd).length
            : allDays.length;
        const pageCount = mobile ? Math.max(1, Math.ceil(closedCount / LEADERBOARD_SCORING_WINDOW_DAYS)) : 1;
        const pageIndex = mobile ? Math.max(0, Math.min(pageCount - 1, mobileLeaderboardPage)) : 0;

        if (!mobile || pageCount === 1) {
            return { days: allDays, pageIndex, pageCount, mobile };
        }

        const end = closedCount - (pageIndex * LEADERBOARD_SCORING_WINDOW_DAYS);
        const start = Math.max(0, end - LEADERBOARD_SCORING_WINDOW_DAYS);
        return { days: allDays.slice(start, pageIndex === 0 ? allDays.length : end), pageIndex, pageCount, mobile };
    }

    function updateLeaderboardPager(dayWindow: LeaderboardDayWindow, lastClosedDay?: number): void {
        const pager = document.getElementById("lmxWeekPager");
        const olderButton = optionalElement("lmxWeekOlder", HTMLButtonElement);
        const newerButton = optionalElement("lmxWeekNewer", HTMLButtonElement);
        const label = document.getElementById("lmxWeekLabel");
        if (!pager || !olderButton || !newerButton || !label) return;

        const visible = dayWindow.mobile && dayWindow.pageCount > 1;
        pager.classList.toggle("lmx-hidden", !visible);
        pager.toggleAttribute("hidden", !visible);

        const firstDay = dayWindow.days[0]?.challengeDay || 1;
        const lastShownDay = dayWindow.days.at(-1)?.challengeDay || firstDay;
        const lastDay = lastClosedDay !== undefined && lastClosedDay >= firstDay ? Math.min(lastClosedDay, lastShownDay) : lastShownDay;
        label.textContent = firstDay === lastDay ? `Day ${firstDay}` : `Days ${firstDay}\u2013${lastDay}`;
        label.setAttribute("aria-label", firstDay === lastDay ? `Day ${firstDay}` : `Days ${firstDay} through ${lastDay}`);

        const focused = document.activeElement;
        olderButton.disabled = !visible || dayWindow.pageIndex >= dayWindow.pageCount - 1;
        newerButton.disabled = !visible || dayWindow.pageIndex === 0;
        if (focused === olderButton && olderButton.disabled && !newerButton.disabled)
            newerButton.focus({ preventScroll: true });
        else if (focused === newerButton && newerButton.disabled && !olderButton.disabled)
            olderButton.focus({ preventScroll: true });
    }

    function setBoardDayColumns(board: HTMLElement, dayCount: number, shownDays: number): void {
        const count = Math.max(1, Math.trunc(Number(dayCount) || 14));
        const shown = String(Math.max(1, Math.min(count, shownDays)));
        if (board.style.getPropertyValue("--lmx-day-count") === String(count) && board.dataset.shownDays === shown) return;
        board.style.setProperty("--lmx-day-count", String(count));
        board.dataset.shownDays = shown;
        fitBoardDays(board);
    }

    /** Wide boards show only whole days: the scored fortnight and its open days fill the room beside the pinned columns. */
    function fitBoardDays(board: HTMLElement): void {
        const scroller = board.closest(".lmx-board-scroll");
        const pinned = Array.from(board.querySelectorAll<HTMLElement>(".lmx-board-row.header > .lmx-sticky-heading"));
        if (!scroller?.clientWidth || !pinned[0]?.offsetWidth) return;
        const slack = parseFloat(board.style.getPropertyValue("--lmx-day-slack")) || 0;
        const rowEnd = pinned[0].parentElement ? parseFloat(getComputedStyle(pinned[0].parentElement).paddingRight) || 0 : 0;
        const available = Math.floor(scroller.clientWidth - rowEnd + slack
            - pinned.reduce((sum, column) => sum + column.getBoundingClientRect().width, 0));
        const fontSize = parseFloat(getComputedStyle(board).fontSize);
        const narrowest = Math.ceil(fontSize * 1.9);
        const days = Math.max(1, Math.min(Number(board.dataset.shownDays) || 14, Math.floor(available / narrowest)));
        const width = Math.max(narrowest, Math.min(Math.round(fontSize * 4.5), Math.floor(available / days)));
        // Only days that scroll under the pinned columns need the last pixels taken up.
        const spare = Number(board.style.getPropertyValue("--lmx-day-count")) > days ? Math.max(0, available - days * width) : 0;
        const next = { "--lmx-day-width": `${width}px`, "--lmx-day-slack": `${spare}px` };
        for (const [name, value] of Object.entries(next)) {
            if (board.style.getPropertyValue(name) !== value) board.style.setProperty(name, value);
        }
    }

    function splitLeaderboardRows(state: PublicState): { active: LeaderboardRow[]; inactive: LeaderboardRow[]; visible: LeaderboardRow[] } {
        const all = (state && state.leaderboard) || [];
        const active = all.filter(row => !row.challengeInactive);
        const inactive = all.filter(row => row.challengeInactive);
        return {
            active,
            inactive,
            visible: showInactiveLeaderboard ? [...active, ...inactive] : active
        };
    }

    function leaderboardScoringWindowDays(state: PublicState): number {
        if (state.scoringWindow) return Math.max(0, state.scoringWindow.endDay - state.scoringWindow.startDay + 1);
        const dayCount = (state?.days || []).length || state?.durationDays || LEADERBOARD_SCORING_WINDOW_DAYS;
        return Math.min(LEADERBOARD_SCORING_WINDOW_DAYS, Math.max(1, Math.trunc(Number(dayCount) || LEADERBOARD_SCORING_WINDOW_DAYS)));
    }

    function isInScoringWindow(day: number, state: PublicState): boolean {
        const end = state.scoringWindow?.endDay ?? (state.days.at(-1)?.challengeDay || state.durationDays);
        const start = state.scoringWindow?.startDay ?? Math.max(1, end - LEADERBOARD_SCORING_WINDOW_DAYS + 1);
        return day >= start && day <= end;
    }

    function reportingDayClasses(day: number, state: PublicState): string {
        const end = state.scoringWindow?.endDay;
        if (end === undefined || day <= end) return "";
        return " lmx-reporting-open" + (day === end + 1 ? " lmx-reporting-start" : "");
    }

    function boardDayClasses(day: number, state: PublicState): string {
        return reportingDayClasses(day, state) + (isInScoringWindow(day, state) ? " lmx-day-counted" : "");
    }

    function reportingDayTitle(day: number, state: PublicState): string {
        return state.scoringWindow && day > state.scoringWindow.endDay
            ? " · Reporting open; not yet included in standings" : "";
    }

    function updateInactiveToggle(state: PublicState): void {
        const button = document.getElementById("lmxInactiveToggle");
        if (!button) return;
        const rows = splitLeaderboardRows(state);
        button.classList.toggle("lmx-hidden", rows.inactive.length === 0);
        button.setAttribute("aria-pressed", showInactiveLeaderboard ? "true" : "false");
        button.setAttribute("aria-label", showInactiveLeaderboard
            ? "Hide resting participants"
            : `Show resting participants (${rows.inactive.length})`);
        button.textContent = showInactiveLeaderboard ? "Hide resting" : `Show resting (${rows.inactive.length})`;
    }

    function hasManuallyScrolled(scroller: Element): boolean {
        const previousAutoScrollLeft = autoScrollPositions.get(scroller)?.left;
        return previousAutoScrollLeft !== undefined && Math.abs(scroller.scrollLeft - previousAutoScrollLeft) > 1;
    }

    function rememberDayScroll(this: Element): void {
        const position = autoScrollPositions.get(this);
        if (position) position.manual = hasManuallyScrolled(this);
    }

    // Resize runs before the scroll event from a browser clamp. A strip can
    // widen and narrow again before its ResizeObserver sees any new size.
    window.addEventListener("resize", () => {
        for (const strip of [boardScrollObservedElement, dashboardScrollObservedElement]) {
            if (!strip?.isConnected) continue;
            const position = autoScrollPositions.get(strip);
            if (!position || position.manual) continue;
            const left = strip.scrollLeft;
            if (Math.abs(left - position.left) <= 1) continue;
            const width = strip.clientWidth;
            if (!width) continue;
            position.left = Math.min(position.left, strip.scrollWidth - width);
            if (Math.abs(left - position.left) > 1) strip.scrollLeft = position.left;
        }
    });

    function scrollBoardToLatestDay() {
        const scroller = document.querySelector<HTMLElement>("#lmxBoardSection .lmx-board-scroll");
        if (!scroller) return;

        const boardElement = document.getElementById("lmxBoard");
        if (boardElement) fitBoardDays(boardElement);

        // Narrower days can make the browser pull the position in; at the latest day that is not a manual scroll.
        const followsLatest = () => !hasManuallyScrolled(scroller) || scroller.scrollLeft >= scroller.scrollWidth - scroller.clientWidth - 1;
        const syncHistory = (follow: boolean) => {
            const end = Math.max(0, scroller.scrollWidth - scroller.clientWidth);
            // Links in a scroll region can remove its native Tab stop. Phones page instead.
            const tabIndex = end > 0 && !mobileLeaderboardMedia?.matches ? 0 : -1;
            if (scroller.tabIndex !== tabIndex) scroller.tabIndex = tabIndex;
            if (!follow) return;
            scroller.scrollLeft = end;
            autoScrollPositions.set(scroller, { left: scroller.scrollLeft, manual: false });
        };
        const scrollRight = () => {
            if (scroller.isConnected && scroller.clientWidth) syncHistory(followsLatest());
        };

        requestAnimationFrame(() => {
            scrollRight();
            requestAnimationFrame(scrollRight);
            window.setTimeout(scrollRight, 120);
            window.setTimeout(scrollRight, 500);
            window.setTimeout(scrollRight, 1200);
        });

        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(scrollRight).catch(() => { });
        }

        if (window.ResizeObserver && boardScrollObservedElement !== scroller) {
            if (boardScrollObserver) boardScrollObserver.disconnect();
            boardScrollObservedElement = scroller;
            scroller.addEventListener("scroll", rememberDayScroll, { passive: true });
            const board = document.getElementById("lmxBoard");
            boardScrollObserver = new ResizeObserver(() => {
                if (!scroller.isConnected || !scroller.clientWidth) return;
                const follow = followsLatest();
                if (board) fitBoardDays(board);
                syncHistory(follow);
            });
            boardScrollObserver.observe(scroller);
            if (board) boardScrollObserver.observe(board);
        }
    }

    function scrollDashboardToLatestDay() {
        const scroller = document.querySelector<HTMLElement>("#lmxTrack .lmx-dashboard-scroll");
        if (!scroller) return;

        const scrollCurrentDayIntoFocus = () => {
            if (!scroller.isConnected || !scroller.clientWidth) return;
            const preserveManualScroll = hasManuallyScrolled(scroller);
            const grid = scroller.querySelector<HTMLElement>(".lmx-dashboard-grid");
            const header = grid?.querySelector<HTMLElement>(".lmx-dashboard-row-head");
            const dayStrip = header?.querySelector<HTMLElement>(".lmx-dashboard-days");
            const stickyColumn = header?.querySelector<HTMLElement>(".lmx-dashboard-corner");
            if (!grid || !header || !dayStrip || !stickyColumn) return;

            const gap = parseFloat(getComputedStyle(header).columnGap) || 0;
            const cellGap = parseFloat(getComputedStyle(dayStrip).columnGap) || 0;
            const stickyWidth = stickyColumn.offsetWidth + gap;
            const availableWidth = Math.max(1, scroller.clientWidth - stickyWidth);
            const preferredCellWidth = parseFloat(getComputedStyle(grid).fontSize) * 1.4;
            const visibleColumns = Math.max(1, Math.floor((availableWidth + cellGap) / (preferredCellWidth + cellGap)));
            const cellWidth = (availableWidth - (visibleColumns - 1) * cellGap) / visibleColumns;
            // Fill the visible history with whole columns, including beside the pinned labels.
            grid.style.setProperty("--lmx-dashboard-day-width", `${cellWidth}px`);
            if (preserveManualScroll) return;

            const currentDay = scroller.querySelector<HTMLElement>(".lmx-dashboard-row-head .lmx-dashboard-day.today");
            const maxScroll = Math.max(0, scroller.scrollWidth - scroller.clientWidth);
            let centered = maxScroll;
            if (currentDay) {
                const dayOffset = currentDay.getBoundingClientRect().left - dayStrip.getBoundingClientRect().left;
                centered = dayOffset - Math.floor((visibleColumns - 1) / 2) * (cellWidth + cellGap);
            }
            scroller.scrollLeft = Math.max(0, Math.min(maxScroll, centered));
            autoScrollPositions.set(scroller, { left: scroller.scrollLeft, manual: false });
        };

        requestAnimationFrame(() => {
            scrollCurrentDayIntoFocus();
            requestAnimationFrame(scrollCurrentDayIntoFocus);
        });

        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(scrollCurrentDayIntoFocus).catch(() => { });
        }

        if (window.ResizeObserver && dashboardScrollObservedElement !== scroller) {
            if (dashboardScrollObserver) dashboardScrollObserver.disconnect();
            dashboardScrollObservedElement = scroller;
            scroller.addEventListener("scroll", rememberDayScroll, { passive: true });
            dashboardScrollObserver = new ResizeObserver(scrollCurrentDayIntoFocus);
            dashboardScrollObserver.observe(scroller);
            const dashboard = scroller.querySelector(".lmx-dashboard-grid");
            if (dashboard) dashboardScrollObserver.observe(dashboard);
        }
    }

    // An empty board is one message across the board, not a row of blank day boxes.
    function emptyBoardRow(days: DaySummary[], hiddenInactive: LeaderboardRow[]): string {
        const hasHiddenInactive = hiddenInactive.length > 0 && !showInactiveLeaderboard;
        const message = hasHiddenInactive ? "No active participants" : "No one has joined yet";
        return `<div class="lmx-board-row lmx-empty-row" role="row">
            <div class="lmx-name" role="cell" aria-colspan="3">
                <span class="lmx-empty-name">${esc(message)}</span>
                ${hasHiddenInactive ? restingFacesHtml(hiddenInactive) : ""}
            </div>
        </div>`;
    }

    function emptyRosterRow(days: DaySummary[], hiddenInactive: LeaderboardRow[]): string {
        const hasHiddenInactive = hiddenInactive.length > 0 && !showInactiveLeaderboard;
        const message = hasHiddenInactive ? "No active participants" : "No one has joined yet";
        return `<div class="lmx-board-row lmx-roster-row lmx-empty-row" role="row">
            <div class="lmx-name" role="cell" aria-colspan="2">
                <span class="lmx-empty-name">${esc(message)}</span>
                ${hasHiddenInactive ? restingFacesHtml(hiddenInactive) : ""}
            </div>
        </div>`;
    }

    // While everyone rests, the empty board still shows who is behind the toggle.
    function restingFacesHtml(rows: LeaderboardRow[]): string {
        const pictured = rows.filter(row => participantAvatarDetails(row, row.displayName).hasProfileImage);
        const shown = (pictured.length ? pictured : rows).slice(0, 7);
        const faces = shown.map(row => {
            const avatar = participantAvatarDetails(row, row.displayName);
            return `<span class="lmx-participant-avatar${avatar.hasProfileImage ? "" : " placeholder"}" ${participantAvatarHydrationAttributes("participant", row.participantId, row.displayName, avatar.hasProfileImage)} aria-hidden="true">
                <img src="${escAttr(avatar.image)}" alt="" loading="lazy" decoding="async">
            </span>`;
        }).join("");
        const more = rows.length - shown.length;
        return `<span class="lmx-resting-faces" aria-hidden="true">${faces}${more > 0 ? `<span class="lmx-resting-more">+${more}</span>` : ""}</span>`;
    }

    function renderCheckIns(days: EligibleDay[], containerId = "lmxCheckinList"): void {
        const container = document.getElementById(containerId || "lmxCheckinList");
        if (!container) return;
        const previousForm = container.querySelector<HTMLFormElement>(".lmx-checkin-card");
        if (!days.length) {
            checkInFieldsResize.disconnect();
            if (previousForm) clearPendingNotePreviews(checkInDayKey(previousForm));
            container.innerHTML = emptyCheckInHtml();
            return;
        }

        const orderedDays = [...days].sort((a, b) => a.challengeDay - b.challengeDay);
        const activeDay = pickActiveCheckInDay(orderedDays);
        const daySnapshot = JSON.stringify(activeDay);
        const keepForm = previousForm && checkInDayKey(previousForm) === checkInDraftKey(activeDay)
            && renderedCheckInDays.get(previousForm) === daySnapshot;
        if (keepForm) {
            // Background saves refresh shared results without disconnecting the active controls.
            container.querySelector(".lmx-checkin-switcher")?.remove();
            previousForm.insertAdjacentHTML("beforebegin", checkInSwitcherHtml(orderedDays, activeDay));
            const draft = collectCheckInDraft(previousForm);
            for (const question of QUESTIONS) {
                const plant = previousForm.querySelector<HTMLElement>(`.lmx-question[data-key='${question.key}'] .lmx-plant`);
                if (plant) plant.outerHTML = habitPlantHtml(question, lifetimeHabitEvidence(question.key),
                    draft[question.key], originalCheckInValue(previousForm, question.key), activeDay.challengeDay);
            }
        } else {
            checkInFieldsResize.disconnect();
            if (previousForm) clearPendingNotePreviews(checkInDayKey(previousForm));
            container.innerHTML = checkInSwitcherHtml(orderedDays, activeDay) + checkInCardHtml(activeDay);
            if (container.closest(".lmx-checkin-dialog-panel")) observeCheckInFields(container);
        }
        container.querySelectorAll<HTMLButtonElement>(".lmx-checkin-switcher button").forEach(button => {
            button.addEventListener("click", () => {
                selectedCheckInDay = Number(button.dataset.day);
                renderCheckIns(participantState?.eligibleDays || orderedDays, containerId);
                container.querySelector<HTMLButtonElement>(`.lmx-checkin-switcher button[data-day='${selectedCheckInDay}']`)?.focus({ preventScroll: true });
            });
        });
        if (keepForm) {
            updateCheckInSaveState(previousForm);
            return;
        }
        container.querySelectorAll<HTMLInputElement>(".lmx-answer-input").forEach(input => {
            input.addEventListener("change", () => {
                if (!input.checked) return;
                const question = input.closest<HTMLElement>(".lmx-question");
                const form = input.form;
                if (!question || !form) return;
                const value = clampHabitValue(Number(input.value));
                const wasComplete = form.dataset.lmxComplete === "true";
                syncGrowthControl(question, value);
                updateCheckInSaveState(form);
                popHabitAnswer(question, input);
                tendPlant(question, value);
                // The fourth answer gets one short moment: the rail glows and Save springs ready.
                if (!wasComplete && form.dataset.lmxComplete === "true") playCheckInMoment(form, "complete");
            });
        });
        container.querySelectorAll<HTMLFormElement>("form").forEach(form => {
            renderedCheckInDays.set(form, daySnapshot);
            form.querySelector<HTMLButtonElement>("[data-checkin-reset]")?.addEventListener("click", () => resetCheckIn(form));
            const noteInput = form.querySelector<HTMLTextAreaElement>("textarea[data-mention-input]");
            if (noteInput) {
                wireMentionAutocomplete(noteInput, () => updateCheckInSaveState(form));
                noteInput.addEventListener("focus", () => {
                    // Native focus can stop with only the first line above Save.
                    const fields = noteInput.closest<HTMLElement>(".lmx-checkin-dialog-panel .lmx-checkin-fields");
                    if (fields) window.lwcKeepPanelFocusVisible?.(fields);
                });
            }
            wireNotePhotoPicker(form, () => updateCheckInSaveState(form), () => checkInSaving?.key !== checkInDayKey(form));
            resumeCheckInMoment(form);
            form.addEventListener("submit", event => {
                event.preventDefault();
                submitCheckIn(form);
            });
        });
    }

    function pickActiveCheckInDay(days: EligibleDay[]): EligibleDay {
        const current = days.find(day => day.challengeDay === selectedCheckInDay);
        if (current) return current;

        const missing = [...days]
            .filter(day => !day.existing)
            .sort((a, b) => a.challengeDay - b.challengeDay)[0];
        const fallback = missing || days.at(-1);
        if (!fallback) throw new Error("At least one eligible check-in day is required.");
        selectedCheckInDay = fallback.challengeDay;
        return fallback;
    }

    function checkInSwitcherHtml(days: EligibleDay[], activeDay: EligibleDay): string {
        if (days.length < 2) return "";

        return `<div class="lmx-checkin-switcher" aria-label="Eligible check-in days">
            ${days.map(day => {
                const isActive = day.challengeDay === activeDay.challengeDay;
                const key = checkInDraftKey(day);
                const status = checkInErrors.get(key)?.label ?? (checkInDrafts.has(key) ? "In progress" : day.existing ? "Saved" : "Due");
                return `<button type="button" data-day="${day.challengeDay}" data-draft-key="${escAttr(checkInDraftKey(day))}" data-saved="${!!day.existing}" aria-pressed="${isActive ? "true" : "false"}">
                    <strong>${esc(checkInDayLabel(day))}</strong>
                    <span>${esc(formatShortDateLabel(day.date))}</span>
                    <em${isActive ? ' class="visually-hidden"' : ""}>${status}</em>
                </button>`;
            }).join("")}
        </div>`;
    }

    function habitQuestionIconHtml(key: HabitKey): string {
        const icon = {
            sleep: `<path class="filled" d="M15.2 2.8a8.8 8.8 0 1 0 6 13.9A9.5 9.5 0 0 1 15.2 2.8Z"></path>`,
            exercise: `<path d="M3 9v6M6 7v10M18 7v10M21 9v6M6 12h12"></path>`,
            nutrition: `<path d="M4 12h16c0 5-3.6 8-8 8s-8-3-8-8Z"></path><path d="M13 10c.5-4 3.2-6 7-6-.4 3.8-2.6 6-7 6Zm0 0-2.5-3"></path>`,
            vices: `<path d="M12 3 20 6v5c0 5-3.2 8.3-8 10-4.8-1.7-8-5-8-10V6l8-3Z"></path><path d="m9 12 2 2 4-5"></path>`
        }[key];
        return `<span class="lmx-question-icon" aria-hidden="true"><svg viewBox="0 0 24 24" focusable="false">${icon}</svg></span>`;
    }

    function answerFaceIconHtml(tone: AnswerTone): string {
        const mouthPath = {
            no: "M15.5 33C18.5 26 29.5 26 32.5 33",
            somewhat: "M16 30H32",
            yes: "M15.5 27C18.5 34 29.5 34 32.5 27"
        }[tone];
        return `<svg class="lmx-answer-face-icon" viewBox="0 0 48 48" focusable="false">
            <circle class="lmx-answer-face-outline" cx="24" cy="24" r="20"></circle>
            <circle class="lmx-answer-face-eye" cx="18" cy="20" r="2.2"></circle>
            <circle class="lmx-answer-face-eye" cx="30" cy="20" r="2.2"></circle>
            <path class="lmx-answer-face-mouth" d="${mouthPath}"></path>
        </svg>`;
    }

    // Older multipart captions can still contain CRLF, even after a receipt refresh.
    function textareaText(text: string | null | undefined): string {
        return (text ?? "").replace(/\r\n?/g, "\n");
    }

    function discussionCharacterLimit(originalBody = ""): number {
        const row = publicState?.leaderboard.find(candidate => candidate.participantId === participantState?.participant.id);
        const limit = row?.characterAllowance?.limit ?? 146 + Math.min(154, Math.max(0, row?.totalPoints || 0));
        return Math.max(limit, originalBody.length);
    }

    // The wait indicator belongs to the current request. Keep both the
    // busy state and its child nodes intact when the same button refreshes.
    function updateButtonBusy(button: HTMLButtonElement, busy: boolean): void {
        const value = busy ? "true" : null;
        if (button.ariaBusy !== value) button.ariaBusy = value;
    }

    function updateControlText(element: HTMLElement, value: string): void {
        if (element.textContent === value) return;
        // Preserve the text node so counters do not look like inserted UI to
        // the shared page observers on every keystroke.
        if (element.childNodes.length === 1 && element.firstChild instanceof Text) element.firstChild.data = value;
        else element.textContent = value;
    }

    function characterAllowanceDescription(characterLimit: number): string {
        const row = publicState?.leaderboard.find(candidate => candidate.participantId === participantState?.participant.id);
        const points = row?.characterAllowance?.challengePoints ?? Math.min(154, Math.max(0, row?.totalPoints || 0));
        const behind = row?.characterAllowance?.ultimateLeagueAthletesBehind || 0;
        const breakdown = `146 base + ${points} Challenge points + ${behind} athletes behind you in the Ultimate League`;
        return characterLimit > discussionCharacterLimit()
            ? `Saved text allowance: ${characterLimit} characters. ${breakdown}` : breakdown;
    }

    function checkInCharacterLimit(form: HTMLFormElement): number {
        return discussionCharacterLimit(form.dataset.originalNote || "");
    }

    function checkInCardHtml(day: EligibleDay): string {
        const existing: Partial<CheckInDraft> = day.existing || {};
        const draft = checkInDrafts.get(checkInDraftKey(day));
        const practice = day.countsForScore === false;
        const hasExisting = !!day.existing;
        const note = textareaText(existing.note).trim();
        const savedImages = Array.isArray(existing.images) ? existing.images : [];
        const savedImageHtml = editableSavedPhotosHtml(savedImages, String(day.challengeDay), draft?.removedPhotoNames);
        const photoSlotsLeft = Math.max(0, MAX_NOTE_PHOTOS - savedImages.length);
        const questions = QUESTIONS.map(q => {
            const savedValue = existing[q.key];
            const originalValue = typeof savedValue === "number" ? clampHabitValue(savedValue) : null;
            const current = draft?.[q.key] ?? originalValue;
            const evidence = lifetimeHabitEvidence(q.key);
            const answerName = `lmx-answer-${day.challengeDay}-${q.key}`;
            const answers = ANSWERS.map(answer => `<label class="lmx-answer-option" data-answer="${answer.tone}">
                <input class="lmx-answer-input" type="radio" name="${answerName}" value="${answer.value}" aria-label="${escAttr(answer.label)}"${answer.value === current ? " checked" : ""} data-lwc-pop-skip required>
                <span class="lmx-answer-face" aria-hidden="true">${answerFaceIconHtml(answer.tone)}</span>
            </label>`).join("");
            return `<div class="lmx-question" data-key="${q.key}">
                <div class="lmx-question-label">${habitQuestionIconHtml(q.key)}<span>${q.text}</span></div>
                <div class="lmx-growth-control">
                    ${habitPlantHtml(q, evidence, current, originalValue, day.challengeDay)}
                    <div class="lmx-answer-options" role="radiogroup" aria-label="${escAttr(q.text)}">
                        ${answers}
                    </div>
                </div>
            </div>`;
        }).join("");

        const originalAttrs = QUESTIONS
            .map(q => `data-original-${q.key}="${typeof existing[q.key] === "number" ? existing[q.key] : ""}"`)
            .join(" ");

        return `<form class="lmx-checkin-card" aria-label="${escAttr(`Check-in for ${checkInDayLabel(day)}, ${formatCheckInDate(day.date)}`)}" data-day="${day.challengeDay}" data-draft-key="${escAttr(checkInDraftKey(day))}" data-saved="${hasExisting ? "true" : "false"}" ${originalAttrs} data-original-note="${escAttr(note)}">
            <h3><span data-check-in-day-label>${esc(checkInDayLabel(day))}</span> <span class="lmx-phase">${esc(formatCheckInDate(day.date))}</span></h3>
            ${practice ? `<div class="lmx-practice-note"><strong>Practice check-in.</strong><span>Counts for checked-in days and streak, not points.</span></div>` : ""}
            <div class="lmx-checkin-entry">
            <div class="lmx-checkin-fields">
            ${questions}
            <div class="lmx-field lmx-mention-field">
                <div class="lmx-checkin-note-head">
                <label for="lmx-note-${day.challengeDay}">Remarks</label>
                <div class="lmx-note-photo-picker">
                    ${notePhotoPickerHtml(`lmx-note-${day.challengeDay}`, photoSlotsLeft <= 0, `lmx-note-photos-${day.challengeDay}`)}
                    <span id="lmx-note-${day.challengeDay}-count" class="lmx-note-character-count" data-note-character-count></span>
                </div>
                </div>
                <div class="lmx-checkin-note-editor">
                    <textarea id="lmx-note-${day.challengeDay}" data-character-limit="${discussionCharacterLimit(note)}" placeholder="Visible publicly"
                        data-mention-input role="combobox" aria-autocomplete="list" aria-haspopup="listbox" aria-expanded="false"
                        aria-controls="lmx-mentions-${day.challengeDay}" aria-describedby="lmx-note-${day.challengeDay}-count">\n${esc(draft?.note ?? note)}</textarea>
                </div>
                <div id="lmx-mentions-${day.challengeDay}" class="lmx-mention-options" role="listbox" aria-label="Mention a participant" hidden></div>
            </div>
            <div class="lmx-field lmx-note-photo-field">
                ${savedImageHtml}
                <div class="lmx-note-photo-grid pending" data-photo-previews></div>
                <div class="lmx-photo-feedback" data-photo-feedback role="status" aria-live="polite"></div>
            </div>
            </div>
            <div class="lmx-checkin-actions">
                <div class="lmx-checkin-save-row">
                    <div class="lmx-checkin-progress" data-checkin-progress role="status" aria-live="polite" aria-atomic="true"></div>
                    <button class="lmx-button secondary lmx-checkin-reset" type="button" data-checkin-reset aria-label="Reset this check-in" title="Reset this check-in" hidden><i class="fas fa-rotate-left" aria-hidden="true"></i></button>
                    <button class="lmx-button" type="submit" disabled>Save</button>
                </div>
                <div class="lmx-status" data-checkin-status role="status" aria-live="polite"></div>
            </div>
            </div>
        </form>`;
    }

    // Inline results have two scroll boundaries: their own list and the
    // surrounding page or check-in fields. Keep the editor above the results.
    function revealInlineSuggestion(list: HTMLElement, option: HTMLElement | null): void {
        const fields = list.closest<HTMLElement>(".lmx-checkin-dialog-panel .lmx-checkin-fields");
        if (fields) {
            if (option) window.lwcKeepPanelFocusVisible?.(list, option);
            window.lwcKeepPanelFocusVisible?.(fields, list);
            return;
        }
        const view = window.visualViewport;
        const bottom = (window.lwcPopupBottom?.(list) ?? innerHeight) - 6;
        const top = Math.max(view?.offsetTop ?? 0, window.lwcPageHeaderInset?.(list) ?? 0) + 6;
        // The athlete field and its in-flow matches must fit together, even
        // after the reader has scrolled the field under the sticky header.
        const search = list.parentElement?.querySelector(".lmx-athlete-search");
        const fieldTop = search?.getBoundingClientRect().top;
        let room = view && view.height < innerHeight - 1 ? view.height * 0.4 : null;
        if (fieldTop !== undefined) {
            const fieldSpace = list.getBoundingClientRect().top - fieldTop;
            room = Math.max(44, bottom - top - fieldSpace);
        }
        list.style.setProperty("--lmx-options-room", room === null ? "" : Math.floor(room) + "px");
        if (option) window.lwcKeepPanelFocusVisible?.(list, option);
        const box = list.getBoundingClientRect();
        const start = fieldTop ?? box.top;
        const delta = start < top ? start - top : Math.max(0, box.bottom - bottom);
        if (Math.abs(delta) > 1) window.scrollBy({ top: delta, behavior: "instant" });
    }

    // A wrapped result can be taller than the remaining space above the keyboard.
    // Page through its details without moving the page or changing the selection.
    function pageThroughSuggestion(event: KeyboardEvent): boolean {
        if ((event.key !== "PageDown" && event.key !== "PageUp") || event.altKey || event.ctrlKey
            || event.metaKey || event.shiftKey || !(event.target instanceof HTMLInputElement)) return false;
        const id = event.target.getAttribute("aria-activedescendant");
        const active = id ? document.getElementById(id) : null;
        if (!active?.parentElement) return false;
        const list = active.parentElement;
        const height = list.clientHeight;
        const row = active.getBoundingClientRect();
        if (row.height <= height) return false;
        const top = list.getBoundingClientRect().top + list.clientTop;
        if (row.bottom <= top || row.top >= top + height) return false;
        // Scroll far enough to expose the final fractional pixel of a wrapped row.
        const distance = event.key === "PageDown"
            ? Math.max(0, Math.ceil(row.bottom - top - height))
            : Math.min(0, Math.floor(row.top - top));
        event.preventDefault();
        list.scrollBy({ top: Math.max(-height * 0.8, Math.min(height * 0.8, distance)), behavior: "instant" });
        return true;
    }

    function refitInlineSuggestions(): void {
        const field = document.activeElement;
        const id = field?.getAttribute("aria-activedescendant");
        const option = id ? document.getElementById(id) : null;
        // Opening the athlete search shows matches before the first arrow key.
        const controls = field?.getAttribute("aria-controls");
        const list = option?.parentElement ?? (controls ? document.getElementById(controls) : null);
        if (list?.matches(".lmx-athlete-options, .lmx-mention-options")
            && (!option || window.lwcVisibleOption?.(list, option))) revealInlineSuggestion(list, option);
    }

    function wireMentionAutocomplete(textarea: HTMLTextAreaElement, onValueChanged: () => void): void {
        const controlledList = document.getElementById(textarea.getAttribute("aria-controls") || "");
        if (!(controlledList instanceof HTMLElement)) {
            textarea.addEventListener("input", onValueChanged);
            return;
        }
        const list = controlledList;

        let matches: LeaderboardRow[] = [];
        let currentFocus = -1;
        let completedMention: { start: number; end: number; token: string } | null = null;

        let composing = false;
        textarea.addEventListener("compositionstart", () => { composing = true; closeList(); });
        textarea.addEventListener("compositionend", () => { composing = false; renderSuggestions(); });
        textarea.addEventListener("input", () => {
            onValueChanged();
            if (completedMention) {
                const currentToken = textarea.value.slice(completedMention.start, completedMention.end);
                if (currentToken !== completedMention.token) completedMention = null;
            }
            renderSuggestions();
        });
        textarea.addEventListener("click", renderSuggestions);
        textarea.addEventListener("keyup", event => {
            if (["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) renderSuggestions();
        });
        textarea.addEventListener("keydown", event => {
            if (event.isComposing || composing || list.hidden || textarea.readOnly || textarea.disabled) return;

            if (event.key === "ArrowDown") {
                event.preventDefault();
                currentFocus = matches.length ? (currentFocus + 1) % matches.length : -1;
                syncActiveOption();
            } else if (event.key === "ArrowUp") {
                event.preventDefault();
                currentFocus = matches.length ? (currentFocus <= 0 ? matches.length - 1 : currentFocus - 1) : -1;
                syncActiveOption();
            } else if (event.key === "Enter" && currentFocus >= 0) {
                event.preventDefault();
                selectParticipant(matches[currentFocus]);
            } else if (event.key === "Tab" && currentFocus >= 0) {
                selectParticipant(matches[currentFocus], false);
            } else if (event.key === "Escape") {
                event.preventDefault();
                closeList();
            }
        });
        textarea.addEventListener("blur", () => closeAfterPointerGesture(() => {
            if (document.activeElement !== textarea) closeList();
        }));

        function renderSuggestions(): void {
            if (composing || textarea.readOnly || textarea.disabled) { closeList(); return; }
            const context = activeMentionContext(textarea);
            if (!context || isCompletedMentionContext(context)) { closeList(); return; }
            const rows = mentionableParticipants();
            if (contextContinuesPastParticipant(context, rows)) {
                closeList();
                return;
            }

            const mentionedIds = mentionedParticipantIds(textarea.value, rows);
            if (mentionedIds.size >= MAX_NOTE_MENTIONS) {
                matches = [];
                currentFocus = -1;
                openList(`<div class="lmx-mention-empty" role="option" aria-disabled="true">Five-participant mention limit reached</div>`);
                return;
            }

            const query = normalizeParticipantSearch(context.query);
            const terms = query.split(/\s+/).filter(Boolean);
            const nameCounts = new Map<string, number>();
            for (const participant of challengeParticipants()) {
                const name = participant.displayName.trim().toLocaleLowerCase();
                nameCounts.set(name, (nameCounts.get(name) || 0) + 1);
            }
            matches = rows
                .filter(row => !mentionedIds.has(row.participantId) &&
                    nameCounts.get(row.displayName.trim().toLocaleLowerCase()) === 1 &&
                    terms.every(term => normalizeParticipantSearch(row.displayName).includes(term)))
                .sort((first, second) => {
                    const firstName = normalizeParticipantSearch(first.displayName);
                    const secondName = normalizeParticipantSearch(second.displayName);
                    const firstScore = query && firstName.startsWith(query) ? 0 : firstName.split(/\s+/).some(part => part.startsWith(query)) ? 1 : 2;
                    const secondScore = query && secondName.startsWith(query) ? 0 : secondName.split(/\s+/).some(part => part.startsWith(query)) ? 1 : 2;
                    return firstScore - secondScore || first.displayName.localeCompare(second.displayName);
                })
                .slice(0, 6);
            currentFocus = matches.length ? 0 : -1;

            if (!matches.length) {
                openList(`<div class="lmx-mention-empty" role="option" aria-disabled="true">No participant found</div>`);
                return;
            }

            openList(matches.map((row, index) => {
                const optionId = `${list.id}-option-${index}`;
                return `<div id="${optionId}" class="lmx-mention-option${index === currentFocus ? " autocomplete-active" : ""}" role="option" aria-selected="${index === currentFocus ? "true" : "false"}" data-mention-index="${index}">
                    ${mentionAvatarHtml(row)}
                    <span>${highlightMatch(row.displayName, context.query.trim())}</span>
                </div>`;
            }).join(""));
            list.querySelectorAll<HTMLElement>("[data-mention-index]").forEach(option => {
                option.addEventListener("mousedown", event => {
                    event.preventDefault();
                    const index = Number(option.dataset.mentionIndex);
                    if (Number.isInteger(index) && matches[index]) selectParticipant(matches[index]);
                });
            });
            syncActiveOption();
        }

        function selectParticipant(row: LeaderboardRow | undefined, restoreFocus = true): void {
            if (textarea.readOnly || textarea.disabled) return;
            const context = activeMentionContext(textarea);
            if (!row || !context) return;

            const token = `@${row.displayName}`;
            const suffix = textarea.value.slice(context.end);
            const separator = !suffix ? " " : /^\s/.test(suffix) ? "" : " ";
            const nextValue = textarea.value.slice(0, context.start) + token + separator + suffix;
            const caret = context.start + token.length + separator.length;
            textarea.focus({ preventScroll: true });
            textarea.setSelectionRange(context.start, context.end);
            // insertText preserves the browser undo history; setRangeText is the non-command fallback.
            try { document.execCommand("insertText", false, token + separator); } catch { /* unsupported browser */ }
            if (textarea.value !== nextValue) textarea.setRangeText(nextValue, 0, textarea.value.length, "end");
            textarea.setSelectionRange(Math.min(caret, textarea.value.length), Math.min(caret, textarea.value.length));
            completedMention = {
                start: context.start,
                end: context.start + token.length,
                token
            };
            onValueChanged();
            closeList();
            if (restoreFocus) textarea.focus({ preventScroll: true });
        }

        function openList(html: string): void {
            list.innerHTML = html;
            list.hidden = false;
            textarea.setAttribute("aria-expanded", "true");
        }

        function closeList(): void {
            if (list.hidden && !list.childNodes.length) return;
            list.hidden = true;
            list.innerHTML = "";
            matches = [];
            currentFocus = -1;
            textarea.setAttribute("aria-expanded", "false");
            textarea.removeAttribute("aria-activedescendant");
        }

        function syncActiveOption(): void {
            const options = Array.from(list.querySelectorAll<HTMLElement>("[data-mention-index]"));
            options.forEach((option, index) => {
                const active = index === currentFocus;
                option.classList.toggle("autocomplete-active", active);
                option.setAttribute("aria-selected", active ? "true" : "false");
            });
            const activeOption = currentFocus >= 0 ? options[currentFocus] : null;
            if (activeOption) {
                textarea.setAttribute("aria-activedescendant", activeOption.id);
                revealInlineSuggestion(list, activeOption);
            } else {
                textarea.removeAttribute("aria-activedescendant");
            }
        }

        function isCompletedMentionContext(context: MentionContext): boolean {
            return !!completedMention &&
                context.start === completedMention.start &&
                context.end >= completedMention.end &&
                textarea.value.slice(completedMention.start, completedMention.end) === completedMention.token;
        }

        function contextContinuesPastParticipant(context: MentionContext, rows: LeaderboardRow[]): boolean {
            const query = context.query.toLocaleLowerCase();
            return rows.some(row => {
                const name = row.displayName.toLocaleLowerCase();
                if (!query.startsWith(name) || query.length === name.length) return false;
                if (isMentionWordCharacter(query[name.length])) return false;
                return !rows.some(candidate => candidate.displayName.toLocaleLowerCase().startsWith(query));
            });
        }
    }

    function normalizeParticipantSearch(value: string): string {
        return value.normalize("NFD").replace(/\p{M}/gu, "").trim().toLocaleLowerCase();
    }

    function activeMentionContext(textarea: HTMLTextAreaElement): MentionContext | null {
        const start = textarea.selectionStart;
        const end = textarea.selectionEnd;
        if (start === null || end === null || start !== end) return null;

        const beforeCaret = textarea.value.slice(0, start);
        const mentionStart = beforeCaret.lastIndexOf("@");
        if (mentionStart < 0) return null;
        if (mentionStart > 0 && isMentionWordCharacter(beforeCaret[mentionStart - 1])) return null;

        const query = beforeCaret.slice(mentionStart + 1);
        if (/[\r\n@]/.test(query) || query.length > 80) return null;
        return { start: mentionStart, end: start, query };
    }

    function mentionableParticipants(): LeaderboardRow[] {
        const selfId = participantState?.participant?.id || "";
        return challengeParticipants()
            .filter(row => row.participantId && row.participantId !== selfId && row.displayName.trim())
            .sort((first, second) => first.displayName.localeCompare(second.displayName));
    }

    function challengeParticipants(): LeaderboardRow[] {
        return [...(participantState?.public?.leaderboard || publicState?.leaderboard || [])];
    }

    function mentionedParticipantIds(note: string, participants: LeaderboardRow[]): Set<string> {
        return new Set(findParticipantMentions(note, participants).map(mention => mention.participant.participantId));
    }

    function findParticipantMentions(note: string, participants: LeaderboardRow[]): ParticipantMention[] {
        const matches: ParticipantMention[] = [];
        const lowerNote = note.toLocaleLowerCase();

        [...participants]
            .sort((first, second) => second.displayName.length - first.displayName.length)
            .forEach(participant => {
                const token = `@${participant.displayName}`.toLocaleLowerCase();
                let searchFrom = 0;
                while (searchFrom < lowerNote.length) {
                    const start = lowerNote.indexOf(token, searchFrom);
                    if (start < 0) break;
                    const end = start + token.length;
                    const validStart = start === 0 || !isMentionWordCharacter(note[start - 1]);
                    const validEnd = end === note.length || !isMentionWordCharacter(note[end]);
                    if (validStart && validEnd) matches.push({ start, end, participant });
                    searchFrom = start + 1;
                }
            });

        return matches
            .sort((first, second) => first.start - second.start || (second.end - second.start) - (first.end - first.start))
            .reduce<ParticipantMention[]>((selected, match) => {
                const overlaps = selected.some(existing => existing.start < match.end && match.start < existing.end);
                if (!overlaps) selected.push(match);
                return selected;
            }, []);
    }

    function participantMentionTextHtml(note: string): string {
        let cursor = 0;
        let html = "";
        for (const match of note.matchAll(/(?:https?:\/\/|www\.)[^\s<>"']+/gi)) {
            if (match.index > 0 && /[\p{L}\p{N}_@]/u.test(note[match.index - 1]!)) continue;
            let label = match[0].replace(/[.,!?;:]+$/, "");
            for (const [open, close] of [["(", ")"], ["[", "]"], ["{", "}"]] as const) {
                while (label.endsWith(close) && label.split(close).length > label.split(open).length)
                    label = label.slice(0, -1);
            }
            try {
                const url = new URL(/^www\./i.test(label) ? `https://${label}` : label);
                if (!url.hostname || url.username || url.password) continue;
                html += participantMentionOnlyTextHtml(note.slice(cursor, match.index));
                html += discussionYouTubePreviewHtml(url) || `<a class="lmx-discussion-text-link" href="${escAttr(url.href)}" target="_blank" rel="noopener noreferrer ugc">${esc(label)}</a>`;
                cursor = match.index + label.length;
            } catch { /* Leave malformed URLs as ordinary text. */ }
        }
        return html + participantMentionOnlyTextHtml(note.slice(cursor));
    }

    function discussionYouTubePreviewHtml(url: URL): string {
        const host = url.hostname.replace(/^www\./, "");
        if (url.port) return "";
        let videoId: string | null = null;
        if (host === "youtu.be") {
            videoId = /^\/([\w-]{11})\/?$/.exec(url.pathname)?.[1] || null;
        } else if (["youtube.com", "m.youtube.com", "music.youtube.com"].includes(host)) {
            videoId = url.pathname === "/watch" ? url.searchParams.get("v")
                : /^\/(?:shorts|live|embed)\/([\w-]{11})\/?$/.exec(url.pathname)?.[1] || null;
        }
        if (!videoId || !/^[\w-]{11}$/.test(videoId)) return "";

        const preview = youtubePreviews.get(videoId)?.preview;
        const title = preview?.title || "Watch on YouTube";
        const author = preview?.authorName || "";
        // Keep timestamps on the original link; metadata is shared by video ID.
        // YouTube's external thumbnails are keyed by ID, not local asset versions.
        return `<a class="lmx-discussion-video${preview === undefined ? " is-loading" : ""}" data-youtube-video-id="${videoId}" tabindex="0" href="${escAttr(url.href)}" target="_blank" rel="noopener noreferrer ugc" aria-label="${escAttr(youTubePreviewLabel(preview))}">
            <span class="lmx-discussion-video-details"><span class="lmx-discussion-video-provider">YouTube<svg aria-hidden="true" viewBox="0 0 24 24" width="14" height="14"><path d="M14 4h6v6M20 4l-9 9M10 4H4v16h16v-6" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg></span><span class="lmx-discussion-video-title">${esc(title)}</span><span class="lmx-discussion-video-author">${esc(author)}</span></span>
            <span class="lmx-discussion-video-media"><img src="https://i.ytimg.com/vi/${videoId}/hqdefault.jpg" alt="" width="480" height="360" loading="lazy" decoding="async" referrerpolicy="no-referrer"><span class="lmx-discussion-video-play" aria-hidden="true"><svg viewBox="0 0 24 24" width="24" height="24"><path d="M8 5v14l11-7z" fill="currentColor"/></svg></span></span></a>`;
    }

    interface YouTubePreview { videoId: string; title: string; authorName: string }

    function youTubePreviewLabel(preview?: YouTubePreview | null): string {
        return preview ? `Watch ${preview.title} on YouTube (opens in a new tab)` : "Watch YouTube video (opens in a new tab)";
    }

    function fetchYouTubePreview(videoId: string): Promise<YouTubePreview | null> {
        const cached = youtubePreviews.get(videoId);
        if (cached && cached.expiresAt > Date.now()) return cached.promise;
        const promise = (async (): Promise<YouTubePreview | null> => {
            try {
                const response = await fetch(`/api/previews/youtube/${videoId}`, { signal: AbortSignal.timeout(8000) });
                if (!response.ok) return null;
                const data: unknown = await response.json();
                if (!data || typeof data !== "object") return null;
                const preview = data as Partial<YouTubePreview>;
                return preview.videoId === videoId && typeof preview.title === "string" && preview.title.trim() &&
                    preview.title.length <= 1000 && typeof preview.authorName === "string" && preview.authorName.length <= 500
                    ? { videoId, title: preview.title.trim(), authorName: preview.authorName } : null;
            } catch { return null; }
        })();
        const entry: { preview?: YouTubePreview | null; expiresAt: number; promise: Promise<YouTubePreview | null> } = {
            expiresAt: Infinity, promise: promise.then(preview => {
                entry.preview = preview;
                entry.expiresAt = Date.now() + (preview ? 6 * 60 * 60 * 1000 : 30_000);
                return preview;
            })
        };
        if (youtubePreviews.size >= 512) youtubePreviews.delete(youtubePreviews.keys().next().value!);
        youtubePreviews.set(videoId, entry);
        return entry.promise;
    }

    async function hydrateYouTubePreview(card: HTMLAnchorElement, retry = true): Promise<void> {
        const videoId = card.dataset.youtubeVideoId!;
        const preview = await fetchYouTubePreview(videoId);
        if (!card.isConnected || card.dataset.youtubeVideoId !== videoId) return;
        card.querySelector(".lmx-discussion-video-title")!.textContent = preview?.title || "Watch on YouTube";
        card.querySelector(".lmx-discussion-video-author")!.textContent = preview?.authorName || new URL(card.href).hostname;
        card.setAttribute("aria-label", youTubePreviewLabel(preview));
        card.classList.remove("is-loading");
        if (!preview && retry) window.setTimeout(() => {
            if (card.isConnected) void hydrateYouTubePreview(card, false);
        }, 31_000);
    }

    function discussionPermalink(note: Pick<ParticipantNote, "participantId" | "challengeDay" | "systemPostId">): string {
        const address = note.systemPostId ? `system/${encodeURIComponent(note.systemPostId)}`
            : `post/${encodeURIComponent(note.participantId)}/${note.challengeDay}`;
        // Public links never carry the current page's sign-in or email-action tokens.
        return `/longevitymaxxing#discussion/${address}`;
    }

    function discussionPageThreads(notes: ParticipantNote[]): ParticipantNote[] {
        const ordered = discussionThreadsInHotOrder(notes);
        const keys = new Set(ordered.map(discussionPermalink));
        for (const [key, note] of discussionFeedNotes) if (!keys.has(key)) ordered.push(note);
        if (linkedDiscussionThread && !ordered.some(note => discussionPermalink(note) === discussionPermalink(linkedDiscussionThread!)))
            ordered.push(linkedDiscussionThread);
        return ordered;
    }

    function wireDiscussionNavigation(): void {
        if (isDiscussionHash()) checkInDialogDismissed = true;
        document.getElementById("lmxDiscussionJump")!.addEventListener("click", followDiscussionLink);
        window.addEventListener("hashchange", () => {
            if (location.hash === "#discussion") discussionFeedRestoredAnchor = history.state?.lmxDiscussion?.anchor ?? null;
            void navigateDiscussion(window.location.hash, undefined, true);
        });
        const refreshTimes = () => {
            if (document.hidden) return;
            const now = Date.now();
            document.querySelectorAll<HTMLTimeElement>("time[data-discussion-time]").forEach(time => {
                const label = formatDiscussionTime(time.dateTime, now);
                if (time.textContent !== label) time.textContent = label;
            });
        };
        window.setInterval(refreshTimes, 30_000);
        document.addEventListener("visibilitychange", refreshTimes);

        const tooltip = document.createElement("div");
        tooltip.id = "lmxDiscussionTimeTooltip";
        tooltip.className = "lmx-discussion-time-tooltip";
        tooltip.setAttribute("role", "tooltip");
        tooltip.hidden = true;
        document.body.append(tooltip);
        let tooltipOwner: HTMLElement | null = null;
        let ownerInViewAt: number | null = null;
        let pendingFocus: { min: number; max: number } | null = null;
        const hideTooltip = () => {
            tooltipResize.disconnect();
            tooltip.hidden = true;
            tooltipOwner?.removeAttribute("aria-describedby");
            tooltipOwner = null;
        };
        const placeTooltip = () => {
            if (!tooltipOwner) return;
            const bounds = tooltipOwner.getBoundingClientRect();
            const topEdge = (window.lwcPageHeaderInset?.(tooltipOwner) ?? 0) + 8;
            const bottomEdge = (window.lwcPopupBottom?.(tooltipOwner) ?? window.innerHeight) - 8;
            const { width, height } = tooltip.getBoundingClientRect();
            const above = bounds.top - height - 8;
            const preferred = above >= topEdge ? above : bounds.bottom + 8;
            tooltip.style.left = `${Math.max(12, Math.min(bounds.left, document.documentElement.clientWidth - width - 12))}px`;
            tooltip.style.top = `${Math.max(topEdge, Math.min(preferred, bottomEdge - height))}px`;
            return bounds;
        };
        // A font swap can resize the tooltip or move its anchor as the rest of
        // the page reflows after the viewport event.
        const tooltipResize = new ResizeObserver(placeTooltip);
        const rememberTooltipScroll = () => {
            // The focus scroll can arrive after a resize with the same scroll
            // position but a different layout.
            const y = window.scrollY;
            if (!tooltipOwner || y === ownerInViewAt) return;
            const bounds = tooltipOwner.getBoundingClientRect();
            const focusScroll = pendingFocus && y > pendingFocus.min && y < pendingFocus.max;
            pendingFocus = null;
            ownerInViewAt = focusScroll || (bounds.top < innerHeight && bounds.bottom > 0) ? y : null;
        };
        const showTooltip = (target: EventTarget | null) => {
            const owner = target instanceof Element ? target.closest<HTMLElement>("[data-discussion-exact-time]") : null;
            if (!owner) return;
            hideTooltip();
            tooltipOwner = owner;
            tooltip.textContent = owner.dataset.discussionExactTime || "";
            owner.setAttribute("aria-describedby", tooltip.id);
            tooltip.hidden = false;
            tooltipResize.observe(tooltip);
            tooltipResize.observe(document.body);
            // WebKit can focus an offscreen link before scrolling to it. If a
            // resize intervenes, recognize that scroll in the original layout.
            const bounds = placeTooltip();
            const y = window.scrollY;
            pendingFocus = bounds && document.activeElement === owner && (bounds.bottom <= 0 || bounds.top >= innerHeight)
                ? { min: y + bounds.top - innerHeight, max: y + bounds.bottom }
                : null;
            ownerInViewAt = pendingFocus ? null : y;
        };
        document.addEventListener("mouseover", event => showTooltip(event.target));
        document.addEventListener("focusin", event => showTooltip(event.target));
        document.addEventListener("mouseout", event => {
            if (tooltipOwner && event.target instanceof Node && tooltipOwner.contains(event.target) &&
                document.activeElement !== tooltipOwner &&
                !(event.relatedTarget instanceof Node && tooltipOwner.contains(event.relatedTarget))) hideTooltip();
        });
        document.addEventListener("focusout", hideTooltip);
        document.addEventListener("keydown", event => { if (event.key === "Escape") hideTooltip(); });
        const repositionTooltip = (event: Event) => {
            if (!tooltipOwner || document.activeElement !== tooltipOwner) {
                hideTooltip();
                return;
            }
            // Resize sees the new layout, where the date may already be off screen.
            // Preserve a visible date without undoing a deliberate scroll away.
            if (event.type === "scroll") {
                rememberTooltipScroll();
                placeTooltip();
                return;
            }
            // The mobile standings rebuild and pending scroll events both run
            // after resize. Use the final layout and the reader's latest position.
            const owner = tooltipOwner;
            requestAnimationFrame(() => {
                if (tooltipOwner !== owner || document.activeElement !== owner) return;
                // A deliberate scroll may still be waiting to deliver its event.
                rememberTooltipScroll();
                if (ownerInViewAt !== null) owner.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "instant" });
                placeTooltip();
            });
        };
        window.addEventListener("scroll", repositionTooltip, true);
        window.addEventListener("resize", repositionTooltip);
        window.addEventListener("lwc:sticky-header-change", placeTooltip);
        window.visualViewport?.addEventListener("resize", placeTooltip);
    }

    function isDiscussionHash(): boolean {
        return location.hash === "#discussion" || location.hash.startsWith("#discussion/");
    }

    function followDiscussionLink(event: MouseEvent): void {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const link = event.currentTarget as HTMLAnchorElement;
        event.preventDefault();
        openDiscussionLink(link.href, link.closest<HTMLElement>("article[data-discussion-post-participant-id]") || undefined,
            link.classList.contains("lmx-discussion-count") ? "conversation" : true);
    }

    function openDiscussionLink(href: string, thread: HTMLElement | undefined, readIntent: boolean | "conversation"): void {
        const url = new URL(href, window.location.href);
        if (window.location.hash !== url.hash) {
            // Following a reply stays on this page, so pagehide never saves our place for Back.
            const state = history.state;
            if (location.hash === "#discussion") history.replaceState({ ...state, lmxDiscussion: { anchor: discussionFeedAnchor() } }, "");
            if (searchThread) history.replaceState(state, "", url.href);
            else history.pushState({ ...state, lmxDiscussion: null }, "", url.href);
        }
        void navigateDiscussion(url.hash, thread, readIntent);
    }

    async function navigateDiscussion(hash: string, localThread?: HTMLElement, readIntent: boolean | "conversation" = false): Promise<void> {
        const generation = ++discussionNavigationGeneration;
        CSS.highlights?.delete("lmx-match");
        const tokenAtStart = accessToken;
        const ownerAtStart = participantState?.participant.id;
        document.querySelectorAll(".lmx-discussion-target").forEach(element => element.classList.remove("lmx-discussion-target"));
        document.getElementById("lmxDiscussionLinkStatus")?.remove();
        if (hash === "#discussion") {
            closeCheckInDialog(true, false);
            // Mark this entry so Back and reload can resume it, while fresh links start at the heading.
            history.replaceState({ ...history.state, lmxDiscussion: {} }, "");
            const bookmark = discussionFeedRestoredAnchor;
            discussionFeedRestoredAnchor = null;
            if (searchThread && selectedMatch?.isConnected) {
                setSearchThread(null);
                const unread = document.querySelector<HTMLButtonElement>("[data-find=unread][aria-pressed=true]");
                if (unread && !selectedMatch.querySelector(".lmx-unread-marker")) {
                    unread.click();
                    unread.focus();
                    return;
                }
                selectedMatch.focus({ preventScroll: true });
                window.scrollBy({ top: selectedMatch.getBoundingClientRect().top - selectedMatchTop, behavior: "instant" });
                return;
            }
            if (bookmark) {
                requestAnimationFrame(() => {
                    if (generation === discussionNavigationGeneration) restoreDiscussionFeedAnchor(bookmark);
                });
                return;
            }
            document.getElementById("lmxNotesTitle")!.focus({ preventScroll: true });
            document.getElementById("lmxNotesPanel")!.scrollIntoView({ block: "start", behavior: "instant" });
            return;
        }
        const match = /^#discussion\/(post\/([^/]+)\/(\d+)|system\/([^/]+))(?:\/(replies|reply\/([^/]+)))?$/.exec(hash);
        if (!match) return;
        const permalink = `/longevitymaxxing#discussion/${match[1]}`;
        if (selectedMatch?.isConnected && (searchThread || selectedMatch.dataset.thread === permalink)) setSearchThread(permalink);
        else if (!document.getElementById("lmxSearchResults")!.hidden) syncDiscussionSearchOwner();
        const focusAtStart = document.activeElement;
        // Rendering a shorter page can clamp scrollY without any user input.
        // Only real interaction should cancel the requested navigation's focus.
        let userInterrupted = false;
        const interactionListeners = new AbortController();
        for (const event of ["wheel", "touchmove", "pointerdown", "keydown"])
            document.addEventListener(event, () => { userInterrupted = true; },
                { capture: true, passive: true, signal: interactionListeners.signal });
        const isCurrent = () => generation === discussionNavigationGeneration && window.location.hash === hash &&
            accessToken === tokenAtStart && participantState?.participant.id === ownerAtStart;
        let thread = localThread?.isConnected ? localThread : null;
        const notes = participantState ? participantDiscussionThreads(participantState)
            : publicState ? publicDiscussionThreads(publicState) : [];
        let note = thread?.dataset.feedKey === permalink ? discussionFeedNotes.get(permalink) : undefined;
        note ??= discussionPageThreads(notes).find(candidate => discussionPermalink(candidate) === permalink);
        const status = (message: string, retry = false) => {
            let element = document.getElementById("lmxDiscussionLinkStatus");
            if (!element) {
                element = document.createElement("div");
                element.id = "lmxDiscussionLinkStatus";
                element.className = "lmx-discussion-link-status";
                element.setAttribute("role", "status");
                document.getElementById("lmxNotes")?.before(element);
            }
            element.textContent = message;
            if (retry) {
                const button = document.createElement("button");
                button.type = "button";
                button.className = "lmx-discussion-replies-toggle";
                button.textContent = "Retry";
                button.addEventListener("click", () => void navigateDiscussion(hash, undefined, readIntent || true));
                element.append(" ", button);
            }
            if (!message.startsWith("Loading") && !userInterrupted &&
                (document.activeElement === focusAtStart || document.activeElement === document.body)) {
                element.tabIndex = -1;
                element.focus({ preventScroll: true });
                element.scrollIntoView({ block: "center", behavior: "instant" });
            }
        };
        try {
            if (!note) {
                status("Loading discussion…");
                const result = await lookupDiscussionThread({ participantId: decodeURIComponent(match[2] || ""),
                    challengeDay: Number(match[3] || 0), systemPostId: match[4] ? decodeURIComponent(match[4]) : null });
                if (!isCurrent()) return;
                acceptDiscussionReadContext(result.readContext);
                if (hasProperties(result, "note") && isParticipantNote(result.note)) note = result.note;
                else if (hasProperties(result, "systemPost") && isDiscussionSystemPost(result.systemPost)) note = systemDiscussionThread(result.systemPost);
                else throw new Error("That discussion post is no longer available.");
                if (!searchThread) linkedDiscussionThread = note;
            }
            if (!thread) {
                closeCheckInDialog(true, false);
                syncDiscussionFeed(notes);
                const key = discussionPermalink(note!);
                if (!searchThread && !discussionFeedOrder.includes(key)) discussionFeedOrder.push(key);
                discussionFeedNotes.set(key, note!);
                if (!searchThread) revealDiscussionHistoryThrough(discussionFeedOrder.indexOf(key) + 1);
                renderNotes(notes, !!participantState);
                thread = Array.from(document.querySelectorAll<HTMLElement>("#lmxNotes article[data-discussion-post-participant-id]"))
                    .find(candidate => candidate.dataset.discussionSystemPostId === (note!.systemPostId || "") &&
                        candidate.dataset.discussionPostParticipantId === note!.participantId &&
                        Number(candidate.dataset.discussionPostChallengeDay) === note!.challengeDay) || null;
            }
            if (!thread) return;
            const replyId = match[6] ? decodeURIComponent(match[6]) : null;
            if (searchThread && selectedMatch?.hasAttribute("data-in-remarks"))
                thread.querySelector<HTMLDetailsElement>(".lmx-advice-context")?.setAttribute("open", "");
            if (replyId || match[5] === "replies" || searchThread) setDiscussionHistoryExpanded(thread, true);
            const findReply = () => Array.from(thread!.querySelectorAll<HTMLElement>("[data-discussion-reply-id]"))
                .find(reply => reply.dataset.discussionReplyId === replyId) || null;
            const cursors = new Set<string>();
            while (replyId && !findReply()) {
                const earlier = thread.querySelector<HTMLButtonElement>("[data-discussion-replies-page]");
                const cursor = earlier?.dataset.beforeReplyId;
                if (!earlier || !cursor || cursors.has(cursor)) break;
                cursors.add(cursor);
                status("Loading reply…");
                if (!await loadEarlierDiscussionReplies(earlier, false) || !isCurrent()) {
                    if (isCurrent()) status("Couldn’t load this reply.", true);
                    return;
                }
            }
            if (!isCurrent()) return;
            if (readIntent && !replyId && discussionUnreadFor(note!)?.hasOpeningMention)
                thread.querySelector<HTMLDetailsElement>(".lmx-advice-context")?.setAttribute("open", "");
            const target = replyId ? findReply() : match[5] === "replies"
                ? thread.querySelector<HTMLElement>("[data-discussion-replies-page], [data-discussion-reply-id]") ||
                    thread.querySelector<HTMLElement>("[data-discussion-reply]") || thread : thread;
            if (!target) {
                status("That reply is no longer available.");
                return;
            }
            let archive = target.closest("details");
            while (archive) { archive.open = true; archive = archive.parentElement?.closest("details") || null; }
            document.getElementById("lmxDiscussionLinkStatus")?.remove();
            const userMoved = document.activeElement !== focusAtStart && document.activeElement !== document.body;
            if (userMoved || userInterrupted) return;
            if (match[5] === "replies" && !effectiveDiscussionReplyCount(note)) {
                const reply = thread.querySelector<HTMLButtonElement>("[data-discussion-reply]");
                const composer = thread.querySelector<HTMLTextAreaElement>(".lmx-discussion-reply-slot textarea");
                if (composer) composer.focus();
                else if (reply) openDiscussionReplyComposer(reply);
                else {
                    thread.classList.add("lmx-discussion-target");
                    thread.focus({ preventScroll: true });
                    thread.scrollIntoView({ block: "start", behavior: "instant" });
                }
            } else {
                target.classList.add("lmx-discussion-target");
                target.setAttribute("tabindex", target instanceof HTMLButtonElement ? "0" : "-1");
                target.focus({ preventScroll: true });
                if (searchThread) highlightDiscussionMatch(target);
                const fits = thread.offsetHeight + 140 <= innerHeight;
                if (searchThread && (target === thread || fits))
                    document.getElementById("lmxNotesPanel")!.scrollIntoView({ block: "start", behavior: "instant" });
                else target.scrollIntoView({ block: target === thread ? "start" : "center", behavior: "instant" });
            }
            if (readIntent) await acknowledgeDiscussion(thread, readIntent === "conversation" ? undefined : replyId || undefined);
        } catch (err) {
            if (isCurrent()) status(messageOf(err), true);
        } finally {
            interactionListeners.abort();
        }
    }

    function participantMentionOnlyTextHtml(note: string): string {
        const mentions = findParticipantMentions(note, challengeParticipants());
        if (!mentions.length) return esc(note);

        let cursor = 0;
        let html = "";
        mentions.forEach(mention => {
            html += esc(note.slice(cursor, mention.start));
            const label = note.slice(mention.start, mention.end);
            const athleteUrl = String(mention.participant.athleteUrl || "").trim();
            html += athleteUrl
                ? `<a class="lmx-note-mention linked" href="${escAttr(athleteUrl)}" aria-label="${escAttr(`${mention.participant.displayName}, view athlete profile`)}">${esc(label)}</a>`
                : `<span class="lmx-note-mention">${esc(label)}</span>`;
            cursor = mention.end;
        });
        return html + esc(note.slice(cursor));
    }

    function isMentionWordCharacter(character: string | undefined): boolean {
        return !!character && /[\p{L}\p{N}_]/u.test(character);
    }

    function mentionAvatarHtml(row: LeaderboardRow): string {
        const athlete = findAthleteForParticipant(row);
        const athleteProfileImage = isPlaceholderProfileImage(athlete?.profilePic) ? "" : (athlete?.profilePic || "");
        const image = athleteProfileImage || String(row.profileImageUrl || "").trim();
        const hydrationAttributes = participantAvatarHydrationAttributes("mention", row.participantId, row.displayName, !!image);
        if (image) {
            return `<span class="lmx-mention-avatar" ${hydrationAttributes} aria-hidden="true"><img src="${escAttr(image)}" alt="" loading="lazy" decoding="async"></span>`;
        }
        return `<span class="lmx-mention-avatar fallback" ${hydrationAttributes} aria-hidden="true">${esc(row.displayName.slice(0, 1).toLocaleUpperCase())}</span>`;
    }

    function lifetimeHabitEvidence(key: HabitKey): GardenHabitState {
        const garden = participantState?.garden;
        const direct = garden?.[key];
        if (direct && Number.isFinite(direct.yesCount) && Number.isFinite(direct.noCount)) {
            const yesCount = Math.max(0, Math.trunc(Number(direct.yesCount)));
            const noCount = Math.max(0, Math.trunc(Number(direct.noCount)));
            const vitality = Math.max(0, Math.min(1, Number(direct.vitality) || 0));
            return { yesCount, noCount, vitality };
        }

        const participantId = participantState?.participant?.id;
        const row = participantState?.public?.leaderboard?.find(item => item.participantId === participantId);
        const values = (row?.cells || [])
            .filter(cell => cell.checkedIn && typeof cell[key] === "number")
            .map(cell => clampHabitValue(cell[key]));
        const yesCount = values.filter(value => value === 2).length;
        const noCount = values.filter(value => value === 0).length;
        const vitality = values.reduce((current, value) => applyGardenAnswer(current, value), 0);
        return { yesCount, noCount, vitality };
    }

    function gardenCheckedInDays(): number {
        const direct = Number(participantState?.garden?.checkedInDays);
        if (Number.isFinite(direct)) return Math.max(0, Math.trunc(direct));

        const participantId = participantState?.participant?.id;
        const row = participantState?.public?.leaderboard?.find(item => item.participantId === participantId);
        return (row?.cells || []).filter(cell => cell.checkedIn).length;
    }

    function applyGardenAnswer(vitality: number, answer: number): number {
        const current = Math.max(0, Math.min(1, Number(vitality) || 0));
        const value = clampHabitValue(answer);
        if (value === 2) return current + ((1 - current) * PLANT_YES_GROWTH_RATE);
        if (value === 0) return current * PLANT_NO_RETENTION_RATE;
        return current;
    }

    function reverseGardenAnswer(vitality: number, answer: number): number {
        const current = Math.max(0, Math.min(1, Number(vitality) || 0));
        const value = clampHabitValue(answer);
        if (value === 2) {
            return Math.max(0, Math.min(1, (current - PLANT_YES_GROWTH_RATE) / (1 - PLANT_YES_GROWTH_RATE)));
        }
        if (value === 0) return Math.max(0, Math.min(1, current / PLANT_NO_RETENTION_RATE));
        return current;
    }

    function projectedHistoryPlantState(key: HabitKey, challengeDay: number, preview: number): PlantProjection | null {
        const participantId = participantState?.participant?.id;
        const row = participantState?.public?.leaderboard?.find(item => item.participantId === participantId);
        if (!row) return null;

        const checkedCells = (row.cells || []).filter(cell => cell.checkedIn);
        if (checkedCells.length !== gardenCheckedInDays()) return null;

        const values = checkedCells.map(cell => ({
            challengeDay: cell.challengeDay,
            value: clampHabitValue(Number(cell[key] ?? 1))
        }));
        const existing = values.find(item => item.challengeDay === challengeDay);
        if (existing) existing.value = clampHabitValue(preview);
        else values.push({ challengeDay, value: clampHabitValue(preview) });
        values.sort((left, right) => left.challengeDay - right.challengeDay);

        let yesCount = 0;
        let noCount = 0;
        let vitality = 0;
        values.forEach(item => {
            if (item.value === 2) yesCount++;
            if (item.value === 0) noCount++;
            vitality = applyGardenAnswer(vitality, item.value);
        });
        return { yesCount, noCount, vitality };
    }

    function projectedPlantState(
        evidence: GardenHabitState,
        preview: number | null,
        originalValue: number | null,
        key: HabitKey,
        challengeDay: number
    ): PlantProjection {
        if (preview === null) return { ...evidence };

        const historyProjection = projectedHistoryPlantState(key, challengeDay, preview);
        if (historyProjection) return historyProjection;

        let yesCount = evidence.yesCount;
        let noCount = evidence.noCount;
        if (originalValue === 2) yesCount = Math.max(0, yesCount - 1);
        if (originalValue === 0) noCount = Math.max(0, noCount - 1);

        const baseVitality = originalValue === null
            ? evidence.vitality
            : reverseGardenAnswer(evidence.vitality, originalValue);

        const current = clampHabitValue(preview);
        if (current === 2) yesCount++;
        if (current === 0) noCount++;
        return { yesCount, noCount, vitality: applyGardenAnswer(baseVitality, current) };
    }

    function activeLeafCount(vitality: number): number {
        return Math.max(0, Math.min(PLANT_LEAF_CAPACITY, Math.ceil(plantFoliageProgress(vitality) * PLANT_LEAF_CAPACITY)));
    }

    function plantFoliageProgress(vitality: number): number {
        const current = Math.max(0, Math.min(1, Number(vitality) || 0));
        return Math.max(0, Math.min(1, (current - 0.06) / 0.94));
    }

    function plantPairPosition(rank: number): number {
        let value = Math.max(0, Math.min(31, Math.trunc(rank)));
        let reversed = 0;
        for (let bit = 0; bit < 5; bit++) {
            reversed = (reversed << 1) | (value & 1);
            value >>= 1;
        }
        return (reversed + 15) % 32;
    }

    function plantGrowthRank(nodeIndex: number): number {
        const pair = Math.floor(nodeIndex / 2);
        const sideRank = nodeIndex % 2;
        for (let rank = 0; rank < 32; rank++) {
            if (plantPairPosition(rank) === pair) return (rank * 2) + sideRank;
        }
        return nodeIndex;
    }

    function plantNodeOpacity(vitality: number, growthRank: number): number {
        return Math.max(0, Math.min(1, (plantFoliageProgress(vitality) * PLANT_LEAF_CAPACITY) - growthRank));
    }

    function plantBudOpacity(vitality: number, budIndex: number): number {
        const threshold = 0.72 + ((budIndex / PLANT_BUD_CAPACITY) * 0.24);
        return Math.max(0, Math.min(1, (vitality - threshold) / 0.035));
    }

    function vitalityBand(vitality: number): "struggling" | "steady" | "thriving" {
        if (vitality < 0.34) return "struggling";
        if (vitality < 0.67) return "steady";
        return "thriving";
    }

    function syncGrowthControl(question: HTMLElement, value: number | null): void {
        const current = value === null ? null : clampHabitValue(value);
        const plant = question.querySelector<HTMLElement>(".lmx-plant");
        if (plant) {
            const key = question.dataset.key as HabitKey;
            const challengeDay = Math.max(1, Math.trunc(Number(plant.dataset.challengeDay) || 1));
            const yesCount = Math.max(0, Math.trunc(Number(plant.dataset.yesCount) || 0));
            const noCount = Math.max(0, Math.trunc(Number(plant.dataset.noCount) || 0));
            const baseVitality = Math.max(0, Math.min(1, Number(plant.dataset.baseVitality) || 0));
            const originalText = plant.dataset.originalValue;
            const originalValue = originalText === undefined || originalText === ""
                ? null
                : clampHabitValue(Number(originalText));
            const projection = projectedPlantState(
                { yesCount, noCount, vitality: baseVitality },
                current,
                originalValue,
                key,
                challengeDay);
            plant.dataset.preview = current === null ? "" : String(current);
            plant.dataset.vitality = projection.vitality.toFixed(4);
            plant.dataset.vitalityBand = vitalityBand(projection.vitality);
            plant.dataset.projectedYes = String(projection.yesCount);
            plant.dataset.projectedNo = String(projection.noCount);
            plant.dataset.leafCount = String(activeLeafCount(projection.vitality));
            plant.style.setProperty("--lmx-plant-vitality", projection.vitality.toFixed(4));
            plant.style.setProperty("--lmx-plant-scale", (0.18 + (projection.vitality * 0.82)).toFixed(4));
            plant.style.setProperty("--lmx-trunk-opacity", (0.16 + (projection.vitality * 0.84)).toFixed(4));
            plant.style.setProperty("--lmx-canopy-opacity", (0.02 + (projection.vitality * 0.23)).toFixed(4));
            plant.querySelectorAll<SVGGElement>(".lmx-plant-node").forEach(node => {
                const growthRank = Math.max(0, Math.trunc(Number(node.dataset.growthRank) || 0));
                const opacity = plantNodeOpacity(projection.vitality, growthRank);
                node.style.setProperty("--lmx-node-opacity", opacity.toFixed(4));
                node.classList.toggle("active", opacity > 0);
                node.querySelector<SVGElement>(".lmx-plant-leaf")?.classList.toggle("active", opacity > 0);
            });
            plant.querySelectorAll<SVGGElement>(".lmx-plant-bud").forEach(bud => {
                const budIndex = Math.max(0, Math.trunc(Number(bud.dataset.budIndex) || 0));
                bud.style.setProperty("--lmx-bud-opacity", plantBudOpacity(projection.vitality, budIndex).toFixed(4));
            });
            const title = QUESTIONS.find(item => item.key === key)?.title || "Habit";
            plant.setAttribute("aria-label", plantAriaLabel(title, projection, current));
        }
    }

    function habitPlantHtml(
        question: ChallengeQuestion,
        evidence: GardenHabitState,
        preview: number | null,
        originalValue: number | null,
        challengeDay: number
    ): string {
        const projection = projectedPlantState(evidence, preview, originalValue, question.key, challengeDay);
        const leafCount = activeLeafCount(projection.vitality);
        const seed = QUESTIONS.findIndex(item => item.key === question.key) * 17 + 11;
        const species = {
            sleep: { height: 73, spread: 14, leafWidth: 3.2, leafLength: 8.2, leafRise: 0.55, bend: -2, stemWidth: 2.2 },
            exercise: { height: 64, spread: 17, leafWidth: 5.2, leafLength: 9.5, leafRise: 0.08, bend: 4, stemWidth: 3.5 },
            nutrition: { height: 72, spread: 19, leafWidth: 6.2, leafLength: 11.5, leafRise: 0.38, bend: -4, stemWidth: 3.1 },
            vices: { height: 68, spread: 16, leafWidth: 4.1, leafLength: 8.5, leafRise: 0.28, bend: 5, stemWidth: 2.7 }
        }[question.key];
        const nodes = Array.from({ length: PLANT_LEAF_CAPACITY }, (_, index) => {
            const pairIndex = Math.floor(index / 2);
            const tier = Math.floor(pairIndex / 2);
            const cluster = pairIndex % 2;
            const progress = (tier + 1) / 17;
            const side = index % 2 === 0 ? -1 : 1;
            const stemX = 60 + (species.bend * progress) + (side * cluster * 1.2) + (Math.sin((tier + seed) * 0.74) * 1.1);
            const stemY = 88 - (progress * species.height) + (cluster * 2.8);
            const branchLength = (5 + (((pairIndex * 13) + seed) % species.spread))
                * (cluster ? 0.62 : 1)
                * (0.7 + (progress * 0.3));
            const baseX = stemX + (side * branchLength);
            const baseY = stemY - 1 - (((pairIndex * 7) + seed) % 2);
            const leafLength = species.leafLength * (cluster ? 0.84 : 1) * (0.84 + (progress * 0.16));
            const leafWidth = species.leafWidth * (cluster ? 0.88 : 1) * (0.82 + ((((pairIndex * 5) + seed) % 5) * 0.045));
            const tipX = baseX + (side * leafLength);
            const tipY = baseY - (leafLength * species.leafRise) - ((((pairIndex * 3) + seed) % 3) * 0.45);
            const branch = `M${stemX.toFixed(1)} ${stemY.toFixed(1)} Q${(stemX + (side * branchLength * 0.42)).toFixed(1)} ${(stemY - 2.5).toFixed(1)} ${baseX.toFixed(1)} ${baseY.toFixed(1)}`;
            const leaf = `M${baseX.toFixed(1)} ${baseY.toFixed(1)} C${(baseX + (side * leafLength * 0.28)).toFixed(1)} ${(baseY - leafWidth).toFixed(1)} ${(tipX - (side * leafLength * 0.18)).toFixed(1)} ${(tipY - (leafWidth * 0.58)).toFixed(1)} ${tipX.toFixed(1)} ${tipY.toFixed(1)} C${(tipX - (side * leafLength * 0.14)).toFixed(1)} ${(tipY + (leafWidth * 0.72)).toFixed(1)} ${(baseX + (side * leafLength * 0.22)).toFixed(1)} ${(baseY + (leafWidth * 0.54)).toFixed(1)} ${baseX.toFixed(1)} ${baseY.toFixed(1)} Z`;
            const leafClass = index % 4 === 0 ? "lmx-plant-leaf light" : "lmx-plant-leaf";
            const growthRank = plantGrowthRank(index);
            const opacity = plantNodeOpacity(projection.vitality, growthRank);
            return `<g class="lmx-plant-node${opacity > 0 ? " active" : ""}" data-growth-rank="${growthRank}" style="--lmx-node-opacity: ${opacity.toFixed(4)}">
                <path class="lmx-plant-branch" d="${branch}"></path>
                <path class="${leafClass}${opacity > 0 ? " active" : ""}" d="${leaf}"></path>
                <path class="lmx-plant-leaf-vein" d="M${baseX.toFixed(1)} ${baseY.toFixed(1)} L${tipX.toFixed(1)} ${tipY.toFixed(1)}"></path>
            </g>`;
        }).join("");
        const plantId = `lmx-plant-${question.key}-${challengeDay}`;
        const buds = Array.from({ length: PLANT_BUD_CAPACITY }, (_, index) => {
            const row = Math.floor(index / 2);
            const side = index % 2 === 0 ? -1 : 1;
            const x = 60 + (side * (9 + ((row % 3) * 9))) + (species.bend * (1 - (row / 12)));
            const y = 21 + (row * 9) + (((index + seed) % 3) * 1.4);
            const opacity = plantBudOpacity(projection.vitality, index);
            return `<g class="lmx-plant-bud" data-bud-index="${index}" style="--lmx-bud-opacity: ${opacity.toFixed(4)}" transform="translate(${x.toFixed(1)} ${y.toFixed(1)})">
                <circle class="lmx-plant-bud-petal" cx="-2.2" cy="0" r="2.3"></circle>
                <circle class="lmx-plant-bud-petal" cx="2.2" cy="0" r="2.3"></circle>
                <circle class="lmx-plant-bud-petal" cx="0" cy="-2.1" r="2.3"></circle>
                <circle class="lmx-plant-bud-center" cx="0" cy="0" r="1.5"></circle>
            </g>`;
        }).join("");
        const originalAttribute = originalValue === null ? "" : String(originalValue);
        const vitality = projection.vitality.toFixed(4);

        return `<figure id="${plantId}" class="lmx-plant" data-challenge-day="${challengeDay}" data-yes-count="${evidence.yesCount}" data-no-count="${evidence.noCount}" data-base-vitality="${evidence.vitality.toFixed(4)}" data-original-value="${originalAttribute}" data-projected-yes="${projection.yesCount}" data-projected-no="${projection.noCount}" data-preview="${preview === null ? "" : preview}" data-vitality="${vitality}" data-vitality-band="${vitalityBand(projection.vitality)}" data-leaf-count="${leafCount}" style="--lmx-plant-vitality: ${vitality}; --lmx-plant-scale: ${(0.18 + (projection.vitality * 0.82)).toFixed(4)}; --lmx-trunk-opacity: ${(0.16 + (projection.vitality * 0.84)).toFixed(4)}; --lmx-canopy-opacity: ${(0.02 + (projection.vitality * 0.23)).toFixed(4)}; --lmx-plant-stem-width: ${species.stemWidth}" role="img" aria-label="${escAttr(plantAriaLabel(question.title, projection, preview))}">
            <svg class="lmx-plant-visual" viewBox="0 0 120 128" aria-hidden="true" focusable="false">
                <defs>
                    <linearGradient id="${plantId}-pot" x1="0" x2="1" y1="0" y2="1">
                        <stop offset="0" stop-color="#ffffff"></stop>
                        <stop offset="0.48" stop-color="#dbe3ec"></stop>
                        <stop offset="1" stop-color="#94a3b8"></stop>
                    </linearGradient>
                </defs>
                <ellipse class="lmx-plant-aura" cx="60" cy="61" rx="37" ry="42"></ellipse>
                <ellipse class="lmx-plant-shadow" cx="60" cy="119" rx="38" ry="5"></ellipse>
                <g class="lmx-plant-growth">
                    <path class="lmx-plant-stem" d="M60 93 C${(58 + species.bend).toFixed(1)} 72 ${(63 + species.bend).toFixed(1)} 44 ${(60 + species.bend).toFixed(1)} 16"></path>
                    ${nodes}
                    ${buds}
                </g>
                <ellipse class="lmx-plant-soil" cx="60" cy="91" rx="31" ry="8"></ellipse>
                <path class="lmx-plant-pot" d="M29 91 H91 L85 118 Q60 126 35 118 Z" fill="url(#${plantId}-pot)"></path>
                <path class="lmx-plant-pot-band" d="M32 102 Q60 108 88 102 L87 108 Q60 114 33 108 Z"></path>
                <path class="lmx-plant-pot-shine" d="M39 96 Q37 107 41 116"></path>
                <path class="lmx-plant-pot-rim" d="M27 88 Q60 80 93 88 V96 Q60 104 27 96 Z"></path>
            </svg>
        </figure>`;
    }

    function plantAriaLabel(title: string, projection: PlantProjection, preview: number | null): string {
        if (preview === null) {
            return `${title} plant vitality ${Math.round(projection.vitality * 100)} percent from ${gardenCheckedInDays()} saved check-ins. No answer selected yet.`;
        }
        const current = clampHabitValue(preview);
        const previewText = current === 2
            ? "The selected Yes previews added growth."
            : current === 0
                ? "The selected No previews lost growth."
                : "The selected Somewhat keeps the plant steady.";
        return `${title} plant vitality ${Math.round(projection.vitality * 100)} percent from ${gardenCheckedInDays()} saved check-ins. ${previewText}`;
    }

    function publicDiscussionThreads(state: PublicState): ParticipantNote[] {
        const checkInPosts = Array.isArray(state?.notes) ? state.notes : [];
        return checkInPosts.concat(systemDiscussionThreads(state));
    }

    function participantDiscussionThreads(state: ParticipantState): ParticipantNote[] {
        const checkInPosts = Array.isArray(state?.notes)
            ? state.notes
            : Array.isArray(state?.public?.notes) ? state.public.notes : [];
        return checkInPosts.concat(Array.isArray(state.systemDiscussionPosts) ? state.systemDiscussionPosts.map(systemDiscussionThread)
            : systemDiscussionThreads(state.public));
    }

    function systemDiscussionThreads(state: PublicState | null | undefined): ParticipantNote[] {
        const posts = Array.isArray(state?.systemDiscussionPosts) ? state.systemDiscussionPosts : [];
        return posts.map(systemDiscussionThread);
    }

    function systemDiscussionThread(post: DiscussionSystemPost): ParticipantNote {
        return {
            participantId: post.participantId,
            displayName: post.kind === "announcement" ? "Longevity World Cup" : post.displayName,
            challengeDay: 0,
            date: post.date,
            note: null,
            updatedAtUtc: post.occurredAtUtc,
            lastActivityAtUtc: post.lastActivityAtUtc,
            replyCount: post.replyCount,
            images: [],
            replies: post.replies,
            kind: post.kind,
            systemPostId: post.id,
            announcement: post.announcement || null
        };
    }

    function discussionThreadsInHotOrder(notes: ParticipantNote[], limited = true): ParticipantNote[] {
        const now = Date.now();
        return (Array.isArray(notes) ? notes : [])
            .filter(hasParticipantNoteContent)
            .slice()
            .sort((left, right) => {
                const leftUnread = discussionUnreadPriority(left), rightUnread = discussionUnreadPriority(right);
                const unreadOrder = Number(!!rightUnread) - Number(!!leftUnread) || rightUnread - leftUnread;
                if (unreadOrder) return unreadOrder;
                const adviceOrder = Number(discussionNeedsAdvice(right)) - Number(discussionNeedsAdvice(left));
                if (adviceOrder) return adviceOrder;
                const scoreOrder = Math.round(discussionHotScore(right, now) * 1e9) - Math.round(discussionHotScore(left, now) * 1e9);
                if (scoreOrder) return scoreOrder;
                const activityOrder = discussionActivityTimestamp(right) - discussionActivityTimestamp(left);
                if (activityOrder) return activityOrder;
                const dayOrder = right.challengeDay - left.challengeDay;
                if (dayOrder) return dayOrder;
                const participantOrder = left.participantId < right.participantId ? -1 : left.participantId > right.participantId ? 1 : 0;
                if (participantOrder) return participantOrder;
                return (left.systemPostId || "").localeCompare(right.systemPostId || "");
            })
            .slice(0, limited ? DISCUSSION_THREAD_LIMIT : undefined);
    }

    function discussionNeedsAdvice(note: ParticipantNote): boolean {
        return !unavailableDiscussionThreads.has(discussionPermalink(note)) && !!note.advice && !note.advice.withdrawn && !note.advice.activeAdviceReplyId;
    }

    function discussionHotScore(note: ParticipantNote, now: number): number {
        const daysSinceLatestActivity = Math.max(0, now - discussionActivityTimestamp(note)) / 86_400_000;
        return Math.log2(effectiveDiscussionReplyCount(note) + 1) - (4 * daysSinceLatestActivity);
    }

    function discussionActivityTimestamp(note: ParticipantNote): number {
        const parsed = Date.parse(String(note.lastActivityAtUtc || note.updatedAtUtc || ""));
        return Number.isFinite(parsed) ? parsed : 0;
    }

    function canGiveDiscussionAdvice(advice: AdviceThread | null | undefined, postParticipantId: string): boolean {
        if (!advice || advice.withdrawn || !participantState || !accessToken ||
            participantState.participant.id === postParticipantId || advice.replies.some(reply =>
                reply.isAdvice && !reply.isDeleted && reply.participantId === participantState!.participant.id)) return false;
        return !advice.activeAdviceReplyId || !!advice.betterAdviceParticipantIds?.includes(participantState.participant.id);
    }

    function discussionPostHeaderHtml(note: ParticipantNote, canReply: boolean): string {
        const advice = note.advice;
        const canEdit = canReply && !note.systemPostId && note.participantId === participantState?.participant.id;
        const edit = canEdit ? `<button type="button" class="lmx-discussion-quiet-action lmx-edit-post" data-edit-post
            title="Edit remarks and photos" aria-label="Edit remarks and photos" aria-expanded="false"><i class="fas fa-pen" aria-hidden="true"></i></button>` : "";
        const replyText = advice ? (advice.activeAdviceReplyId ? "Give better advice" : "Give advice") : "Reply";
        canReply = canReply && (!advice || canGiveDiscussionAdvice(advice, note.participantId));
        const replyCount = effectiveDiscussionReplyCount(note);
        const replyLabel = `${replyCount} ${replyCount === 1 ? "reply" : "replies"}`;
        const unreadLink = discussionUnreadLink(note);
        const permalink = discussionPermalink(note);
        const when = discussionTimeHtml(note.updatedAtUtc, permalink, note.kind === "participant-joined" ? "Joined" : "Post updated");
        const day = note.systemPostId ? ""
            : `<span class="lmx-day-chip" title="${escAttr(formatDateLabel(note.date))}">Day ${note.challengeDay}</span>`;
        const separator = '<span aria-hidden="true"> · </span>';
        const fold = replyCount ? `<button type="button" class="lmx-thread-fold" data-discussion-fold="${escAttr(note.displayName)}">
            <i class="fas fa-chevron-down" aria-hidden="true"></i></button>` : "";
        const replies = discussionNeedsAdvice(note) && !replyCount && !unreadLink ? "" : `<span class="lmx-discussion-count-item"${replyCount || unreadLink ? "" : " data-empty"}>${separator}${replyCount || canReply || unreadLink
            ? `<a class="lmx-discussion-count${unreadLink ? " lmx-unread-link" : ""}" data-discussion-link
                data-read-label="${escAttr(replyLabel)}" data-read-href="${escAttr(`${permalink}/replies`)}" href="${escAttr(unreadLink?.href || `${permalink}/replies`)}"
                aria-label="${escAttr(unreadLink ? `Unread: ${unreadLink.label}` : replyCount ? `View ${replyLabel} to ${note.displayName}` : `Reply to ${note.displayName}`)}">${esc(unreadLink?.label || replyLabel)}</a>`
            : `<span>${replyLabel}</span>`}${fold}</span>`;
        const context = [when, day].filter(Boolean).join(separator) + replies;
        const reply = canReply
            ? `<button class="lmx-discussion-reply" type="button"
                data-discussion-reply
                data-post-participant-id="${escAttr(note.participantId)}"
                data-post-challenge-day="${escAttr(note.challengeDay)}"
                data-system-post-id="${escAttr(note.systemPostId || "")}"
                data-post-display-name="${escAttr(note.displayName)}"
                ${advice ? `data-is-advice="true" data-advice-label="${replyText}"` : ""}
                aria-label="${advice ? replyText : `Reply to ${escAttr(note.displayName)}`}"
                aria-expanded="false">
                <i class="fas fa-reply" aria-hidden="true"></i>
                <span>${replyText}</span>
            </button>`
            : "";
        return `<div class="lmx-discussion-post-header">
            <span class="lmx-discussion-post-author">
                ${note.kind === "announcement"
                    ? `<span class="lmx-discussion-author-identity">${discussionAnnouncementIcon}<strong role="heading" aria-level="3">${esc(note.announcement?.title || "")}</strong></span>`
                    : discussionAuthorHtml(note.participantId, note.displayName)}
                ${note.kind === "participant-joined" ? '<span class="lmx-joined-mark" aria-hidden="true"><i class="fas fa-user-plus"></i></span>' : ""}
                <small>${advice?.withdrawn || discussionNeedsAdvice(note) ? `<span class="lmx-advice-badge">${advice?.withdrawn ? "Request withdrawn" : "Needs advice"}</span>` : ""}${context}</small>
            </span>
            <span class="lmx-discussion-post-actions">${edit}${discussionCopyLinkHtml(permalink, "post")}${reply}</span>
        </div>`;
    }

    function adviceRepliesHtml(note: ParticipantNote): string {
        const advice = note.advice!;
        const cached = discussionReplyCache.get(discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId));
        if (cached) reconcileDiscussionReplyRange(cached, note.replies || [], reportedDiscussionReplyCount(note), true);
        for (const reply of [...advice.replies, ...(note.replies || [])]) {
            if (cached?.byId.has(reply.id)) cached.byId.set(reply.id, reply);
        }
        const cursorReplies = mergeDiscussionReplies(new Map((note.replies || []).map(reply => [reply.id, reply])), cached ? Array.from(cached.byId.values()) : []);
        const all = mergeDiscussionReplies(new Map(cursorReplies.map(reply => [reply.id, reply])), advice.replies)
            .map(reply => ({ ...reply, isArchived: advice.withdrawn || !reply.adviceRootId || reply.adviceRootId !== advice.activeAdviceReplyId }));
        const roots = all.filter(reply => reply.isAdvice).sort((a, b) =>
            (a.adviceRank ?? Number.MAX_SAFE_INTEGER) - (b.adviceRank ?? Number.MAX_SAFE_INTEGER) ||
            a.createdAtUtc.localeCompare(b.createdAtUtc) || a.id.localeCompare(b.id));
        const branchHtml = roots.map(root => {
            const active = !root.isArchived && !root.isDeleted;
            const replies = all.filter(reply => !reply.isAdvice && reply.adviceRootId === root.id);
            const conversation = replies.map(reply => discussionReplyHtml(reply, note)).join("");
            return `<section class="lmx-advice-branch${active ? " is-active" : ""}" data-advice-root-id="${escAttr(root.id)}">
                ${active ? `${discussionReplyHtml(root, note)}<div class="lmx-advice-conversation">${conversation}<div class="lmx-advice-compose-slot"></div></div>`
                    : `<details class="lmx-advice-archive"><summary>Earlier advice</summary><div class="lmx-advice-archive-content">
                        ${discussionReplyHtml(root, note)}<div class="lmx-advice-conversation">${conversation}</div>
                    </div></details>`}
            </section>`;
        }).join("");
        const legacy = all.filter(reply => !reply.adviceRootId);
        const remaining = Math.max(0, reportedDiscussionReplyCount(note) - all.length);
        const earliest = cursorReplies[0];
        const earlier = remaining && earliest ? `<button class="lmx-discussion-replies-toggle" type="button" data-discussion-replies-page
            data-post-participant-id="${escAttr(note.participantId)}" data-post-challenge-day="${note.challengeDay}" data-system-post-id=""
            data-before-created-at-utc="${escAttr(earliest.createdAtUtc)}" data-before-reply-id="${escAttr(earliest.id)}"
            data-remaining-earlier-replies="${remaining}">View earlier replies across conversations</button>` : "";
        return `<div class="lmx-discussion-replies lmx-advice-replies" data-discussion-replies data-discussion-total-replies="${reportedDiscussionReplyCount(note)}">
            <div class="lmx-discussion-reply-list">${branchHtml}
                ${legacy.length ? `<details class="lmx-advice-archive"><summary>Before this request</summary>${legacy.map(reply => discussionReplyHtml(reply, note)).join("")}</details>` : ""}
            </div>
            ${earlier}<div class="lmx-discussion-page-status" role="status" aria-live="polite"></div>
        </div>`;
    }

    function discussionRepliesHtml(note: ParticipantNote): string {
        if (note.advice) return adviceRepliesHtml(note);
        const embeddedReplies = Array.isArray(note.replies) ? note.replies : [];
        const reportedReplyCount = reportedDiscussionReplyCount(note);
        const cacheKey = discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId);
        const cacheEntry = discussionReplyCache.get(cacheKey);
        let replies = embeddedReplies;
        let totalCount = reportedReplyCount;
        if (cacheEntry) {
            reconcileDiscussionReplyRange(cacheEntry, embeddedReplies, reportedReplyCount, true);
            replies = mergeDiscussionReplies(cacheEntry.byId, []);
            totalCount = Math.max(replies.length, cacheEntry.latestKnownReplyCount);
        }
        if (!totalCount) return "";

        const remainingEarlier = Math.max(0, totalCount - replies.length);
        const earliest = replies[0] || null;
        const loadEarlier = remainingEarlier > 0 && earliest
            ? `<button class="lmx-discussion-replies-toggle" type="button"
                data-discussion-replies-page
                data-post-participant-id="${escAttr(note.participantId)}"
                data-post-challenge-day="${escAttr(note.challengeDay)}"
                data-system-post-id="${escAttr(note.systemPostId || "")}"
                data-before-created-at-utc="${escAttr(earliest.createdAtUtc)}"
                data-before-reply-id="${escAttr(earliest.id)}"
                data-remaining-earlier-replies="${escAttr(remainingEarlier)}">
                ${earlierRepliesButtonLabel(remainingEarlier)}
            </button>`
            : "";
        return `<div class="lmx-discussion-replies" data-discussion-replies data-discussion-total-replies="${totalCount}">
            ${loadEarlier}
            <button class="lmx-discussion-replies-toggle" type="button" data-discussion-replies-expand hidden></button>
            <div class="lmx-discussion-page-status" role="status" aria-live="polite"></div>
            <div class="lmx-discussion-reply-list">
                ${replies.map(reply => discussionReplyHtml(reply, note)).join("")}
            </div>
            <button class="lmx-discussion-replies-toggle lmx-discussion-collapse" type="button" data-discussion-replies-collapse hidden>
                <i class="fas fa-chevron-up" aria-hidden="true"></i> Show fewer replies
            </button>
        </div>`;
    }

    function discussionQuickReplyHtml(note: ParticipantNote, canReply: boolean): string {
        if (note.advice) return "";
        if (!canReply || !participantState || !accessToken) return "";
        const participant = participantState.participant;
        const row = challengeParticipants().find(candidate => candidate.participantId === participant.id) || null;
        const avatar = discussionAvatarHtml(participant.id, participant.displayName, row);
        return `<button class="lmx-discussion-quick-reply" type="button" data-discussion-quick-reply
            aria-label="Reply to ${escAttr(note.displayName)}" aria-expanded="false">
            <span class="lmx-discussion-quick-avatar" aria-hidden="true">${avatar}</span>
            <span data-discussion-quick-label>Write a reply…</span>
            <i class="fas fa-pen" aria-hidden="true"></i>
        </button>`;
    }

    function updateDiscussionDensity(): void {
        const toggle = requiredButton("lmxFeedCompact");
        toggle.setAttribute("aria-pressed", String(compactDiscussion));
        toggle.title = compactDiscussion ? "Show replies on all posts" : "Fold replies to skim the posts";
        document.getElementById("lmxNotes")!.classList.toggle("is-compact", compactDiscussion);
    }

    function updateDiscussionFold(article: HTMLElement): void {
        const toggle = article.querySelector<HTMLButtonElement>("[data-discussion-fold]");
        const replies = article.querySelector<HTMLElement>("[data-discussion-replies]");
        const key = article.dataset.feedKey;
        if (!toggle || !replies || !key) return;
        // A reply editor or an advice composer lives inside the list. Keep it reachable
        // even if a refresh moves the draft or the reader folds the rest of the feed.
        const writing = !!replies.querySelector("[data-discussion-draft]");
        const loading = !!replies.querySelector("[data-discussion-replies-page][aria-busy=true]");
        if (writing || loading) discussionReplyVisibility.set(key, true);
        const visible = discussionReplyVisibility.get(key) ?? !compactDiscussion;
        const label = visible ? "Hide replies" : "Show replies";
        replies.toggleAttribute("hidden", !visible);
        replies.id ||= `lmx-${key.slice(key.indexOf("#") + 1).replaceAll("/", "-")}-replies`;
        toggle.setAttribute("aria-controls", replies.id);
        toggle.setAttribute("aria-expanded", String(visible));
        toggle.setAttribute("aria-label", `${label} to ${toggle.dataset.discussionFold}`);
        toggle.disabled = writing || loading;
        toggle.title = writing ? "Close the reply editor before hiding replies" : label;
    }

    function updateDiscussionHistoryControls(article: HTMLElement): void {
        updateDiscussionFold(article);
        if (article.classList.contains("lmx-advice-post")) return;
        const replies = article.querySelector<HTMLElement>("[data-discussion-replies]");
        if (!replies) return;
        const items = Array.from(replies.querySelectorAll<HTMLElement>(".lmx-discussion-reply-list > [data-discussion-reply-id]"));
        const earlierItems = items.slice(0, -3);
        const key = discussionThreadKey(String(article.dataset.discussionPostParticipantId || ""), Number(article.dataset.discussionPostChallengeDay), article.dataset.discussionSystemPostId);
        const editingEarlier = earlierItems.some(item => item.querySelector("[data-discussion-draft]"));
        // Never conceal an active editor, including one restored by a background refresh.
        if (editingEarlier) collapsedDiscussionThreads.delete(key);
        const collapsed = collapsedDiscussionThreads.has(key) && earlierItems.length > 0;
        items.forEach((item, index) => { item.hidden = collapsed && index < earlierItems.length; });
        const page = replies.querySelector<HTMLButtonElement>("[data-discussion-replies-page]");
        if (page) page.hidden = collapsed;
        const expand = replies.querySelector<HTMLButtonElement>("[data-discussion-replies-expand]")!;
        expand.hidden = !collapsed;
        expand.textContent = earlierRepliesButtonLabel(Math.max(0, Math.max(items.length, Number(replies.dataset.discussionTotalReplies) || 0) - 3));
        const collapse = replies.querySelector<HTMLButtonElement>("[data-discussion-replies-collapse]")!;
        collapse.hidden = collapsed || !earlierItems.length;
        collapse.disabled = editingEarlier || !!page?.disabled;
        collapse.title = editingEarlier ? "Close the earlier reply edit before collapsing" : "";
    }

    function setDiscussionHistoryExpanded(article: HTMLElement, expanded: boolean): void {
        const key = discussionThreadKey(String(article.dataset.discussionPostParticipantId || ""), Number(article.dataset.discussionPostChallengeDay), article.dataset.discussionSystemPostId);
        const siblings = Array.from(document.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id]"))
            .filter(candidate => candidate.dataset.discussionPostParticipantId === article.dataset.discussionPostParticipantId &&
                candidate.dataset.discussionPostChallengeDay === article.dataset.discussionPostChallengeDay &&
                candidate.dataset.discussionSystemPostId === article.dataset.discussionSystemPostId);
        if (!expanded && siblings.some(candidate => Array.from(candidate.querySelectorAll<HTMLElement>(".lmx-discussion-reply-list > [data-discussion-reply-id]"))
            .slice(0, -3).some(item => item.querySelector("[data-discussion-draft]")))) return;
        if (expanded) {
            collapsedDiscussionThreads.delete(key);
            if (article.dataset.feedKey) discussionReplyVisibility.set(article.dataset.feedKey, true);
        } else collapsedDiscussionThreads.add(key);
        siblings.forEach(updateDiscussionHistoryControls);
    }

    function toggleDiscussionHistory(button: HTMLButtonElement): void {
        const article = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
        if (!article) return;
        const expanded = button.hasAttribute("data-discussion-replies-expand");
        const anchor = article.querySelector<HTMLElement>("[data-discussion-reply-id]:not([hidden])");
        const top = anchor?.getBoundingClientRect().top;
        setDiscussionHistoryExpanded(article, expanded);
        if (expanded && anchor && top !== undefined) {
            const shift = anchor.getBoundingClientRect().top - top;
            const panel = article.closest<HTMLElement>(".lmx-checkin-dialog-panel");
            if (panel) panel.scrollTop += shift;
            else window.scrollBy({ top: shift, behavior: "instant" });
            anchor.focus({ preventScroll: true });
        } else {
            const expand = article.querySelector<HTMLButtonElement>("[data-discussion-replies-expand]");
            expand?.focus({ preventScroll: true });
            expand?.scrollIntoView({ block: "nearest", behavior: "instant" });
        }
    }

    function earlierRepliesButtonLabel(remaining: number): string {
        return `View ${remaining} earlier ${remaining === 1 ? "reply" : "replies"}`;
    }

    function discussionThreadKey(postParticipantId: string, challengeDay: number, systemPostId?: string | null): string {
        return JSON.stringify(systemPostId ? ["system", systemPostId] : [postParticipantId, challengeDay]);
    }

    function effectiveDiscussionReplyCount(note: ParticipantNote): number {
        const reportedCount = reportedDiscussionReplyCount(note);
        const cached = discussionReplyCache.get(discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId));
        return cached
            ? Math.max(reportedCount, cached.latestKnownReplyCount, cached.byId.size)
            : reportedCount;
    }

    function reportedDiscussionReplyCount(note: ParticipantNote): number {
        const embeddedCount = Array.isArray(note.replies) ? note.replies.length : 0;
        return Math.max(embeddedCount, Math.max(0, Number(note.replyCount) || 0));
    }

    function invalidateDiscussionReplyCachesForAuthoritativeState(
        noteCollections: Array<ParticipantNote[] | undefined>
    ): void {
        const authoritativeSnapshots = new Map<string, { replyCount: number; replies: DiscussionReply[] }>();
        noteCollections.forEach(collection => (collection || []).forEach(note => {
            const key = discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId);
            const snapshot = {
                replyCount: reportedDiscussionReplyCount(note),
                replies: Array.isArray(note.replies) ? note.replies : []
            };
            const current = authoritativeSnapshots.get(key);
            if (!current || snapshot.replyCount > current.replyCount ||
                (snapshot.replyCount === current.replyCount && snapshot.replies.length > current.replies.length))
                authoritativeSnapshots.set(key, snapshot);
        }));

        authoritativeSnapshots.forEach((snapshot, key) => {
            const cached = discussionReplyCache.get(key);
            if (!cached) return;
            const cachedCount = Math.max(cached.latestKnownReplyCount, cached.byId.size);
            const latestWindowChanged = snapshot.replyCount === cached.latestKnownReplyCount &&
                snapshot.replies.length > 0 &&
                !discussionLatestReplyIdsMatch(cached.byId, snapshot.replies.map(reply => reply.id));
            if (snapshot.replyCount < cachedCount || latestWindowChanged)
                discussionReplyCache.delete(key);
        });
    }

    function discussionLatestReplyIdsMatch(
        cachedReplies: Map<string, DiscussionReply>,
        latestReplyIds: string[]
    ): boolean {
        if (!latestReplyIds.length) return cachedReplies.size === 0;
        const cachedLatestIds = mergeDiscussionReplies(cachedReplies, [])
            .slice(-latestReplyIds.length)
            .map(reply => reply.id);
        return cachedLatestIds.length === latestReplyIds.length &&
            cachedLatestIds.every((id, index) => id === latestReplyIds[index]);
    }

    function reconcileDiscussionReplyRange(
        entry: DiscussionReplyCacheEntry,
        incomingReplies: DiscussionReply[],
        incomingEndReplyOrdinal: number,
        incomingIsLatestWindow = false
    ): "merged" | "replaced" | "ignored" {
        const incomingById = new Map<string, DiscussionReply>();
        incomingReplies.forEach(reply => {
            if (reply?.id) incomingById.set(reply.id, reply);
        });
        if (!incomingById.size) return "ignored";

        if (incomingIsLatestWindow && incomingEndReplyOrdinal < entry.latestKnownReplyCount)
            return "ignored";

        if (incomingIsLatestWindow && incomingEndReplyOrdinal > entry.latestKnownReplyCount) {
            const replyCountIncrease = incomingEndReplyOrdinal - entry.latestKnownReplyCount;
            const visibleNewReplyCount = Array.from(incomingById.keys())
                .filter(id => !entry.byId.has(id)).length;
            if (visibleNewReplyCount !== replyCountIncrease) {
                entry.byId = incomingById;
                entry.latestKnownReplyCount = incomingEndReplyOrdinal;
                return "replaced";
            }
        }

        const cachedStartReplyOrdinal = entry.latestKnownReplyCount - entry.byId.size + 1;
        const incomingStartReplyOrdinal = incomingEndReplyOrdinal - incomingById.size + 1;
        const ordinalRangesOverlap = incomingStartReplyOrdinal <= entry.latestKnownReplyCount &&
            cachedStartReplyOrdinal <= incomingEndReplyOrdinal;
        const idRangesOverlap = Array.from(incomingById.keys()).some(id => entry.byId.has(id));
        const ordinalRangesTouch = incomingStartReplyOrdinal <= entry.latestKnownReplyCount + 1 &&
            cachedStartReplyOrdinal <= incomingEndReplyOrdinal + 1;

        if (ordinalRangesTouch && (!ordinalRangesOverlap || idRangesOverlap)) {
            mergeDiscussionReplies(entry.byId, Array.from(incomingById.values()));
            entry.latestKnownReplyCount = Math.max(entry.latestKnownReplyCount, incomingEndReplyOrdinal);
            return "merged";
        }

        if (incomingEndReplyOrdinal >= entry.latestKnownReplyCount) {
            entry.byId = incomingById;
            entry.latestKnownReplyCount = incomingEndReplyOrdinal;
            return "replaced";
        }

        return "ignored";
    }

    function rememberLoadedDiscussionReplies(
        payload: DiscussionReplyPagePayload,
        replies: DiscussionReply[]
    ): void {
        const key = discussionThreadKey(payload.postParticipantId, payload.challengeDay, payload.systemPostId);
        let entry = discussionReplyCache.get(key);
        if (entry) {
            const cachedReplies = mergeDiscussionReplies(entry.byId, []);
            const cachedEarliest = cachedReplies[0] || null;
            if (cachedEarliest?.createdAtUtc === payload.beforeCreatedAtUtc &&
                cachedEarliest.id === payload.beforeReplyId) {
                reconcileDiscussionReplyRange(
                    entry,
                    replies,
                    entry.latestKnownReplyCount - entry.byId.size);
                return;
            }
        }

        const snapshot = currentDiscussionReplySnapshot(payload);
        if (!entry) {
            const byId = new Map<string, DiscussionReply>();
            snapshot.replies.forEach(reply => byId.set(reply.id, reply));
            entry = { byId, latestKnownReplyCount: snapshot.replyCount };
            discussionReplyCache.set(key, entry);
        } else if (reconcileDiscussionReplyRange(entry, snapshot.replies, snapshot.replyCount, true) === "ignored") {
            return;
        }
        reconcileDiscussionReplyRange(
            entry,
            replies,
            snapshot.replyCount - snapshot.replies.length);
    }

    function currentDiscussionReplySnapshot(payload: DiscussionReplyPagePayload): {
        replies: DiscussionReply[];
        replyCount: number;
    } {
        const noteCollections = [
            Array.from(discussionFeedNotes.values()),
            participantState?.notes,
            participantState?.public?.notes,
            publicState?.notes,
            systemDiscussionThreads(participantState?.public),
            systemDiscussionThreads(publicState),
            linkedDiscussionThread ? [linkedDiscussionThread] : []
        ];
        const notes = noteCollections.flatMap(collection => (collection || [])
            .filter(note => discussionThreadKey(note.participantId, note.challengeDay, note.systemPostId) ===
                discussionThreadKey(payload.postParticipantId, payload.challengeDay, payload.systemPostId)));
        const cursorMatches = notes.filter(note => {
            const earliest = Array.isArray(note.replies) ? note.replies[0] : null;
            return !!earliest &&
                earliest.createdAtUtc === payload.beforeCreatedAtUtc &&
                earliest.id === payload.beforeReplyId;
        });
        const candidates = cursorMatches.length ? cursorMatches : notes;
        const selected = candidates.reduce<ParticipantNote | null>((best, note) =>
            !best || effectiveDiscussionReplyCount(note) > effectiveDiscussionReplyCount(best) ? note : best, null);
        const replies = selected && Array.isArray(selected.replies) ? selected.replies : [];
        return {
            replies,
            replyCount: selected ? Math.max(replies.length, Math.max(0, Number(selected.replyCount) || 0)) : 0
        };
    }

    function mergeDiscussionReplies(
        byId: Map<string, DiscussionReply>,
        replies: DiscussionReply[]
    ): DiscussionReply[] {
        replies.forEach(reply => {
            if (reply?.id) byId.set(reply.id, reply);
        });
        return Array.from(byId.values()).sort((left, right) => {
            const createdOrder = left.createdAtUtc.localeCompare(right.createdAtUtc);
            return createdOrder || left.id.localeCompare(right.id);
        });
    }

    function discussionQuoteText(context: DiscussionReply["replyTo"]): string {
        if (!context) return "Original reply unavailable";
        return context.body.trim() || "Photo reply";
    }

    function discussionReplyHtml(reply: DiscussionReply, note: Pick<ParticipantNote, "participantId" | "challengeDay" | "systemPostId">): string {
        const permalink = `${discussionPermalink(note)}/reply/${encodeURIComponent(reply.id)}`;
        const quote = discussionQuoteText(reply.replyTo);
        const when = discussionTimeHtml(reply.createdAtUtc, permalink, "Posted");
        const editTime = reply.editedAtUtc ? exactDiscussionTime(reply.editedAtUtc) : "";
        const edited = editTime ? `<span class="lmx-discussion-edited" tabindex="0" data-discussion-exact-time="${escAttr(`Edited ${editTime}`)}"
            aria-label="${escAttr(`Edited ${editTime}`)}">edited</span>` : "";
        const ownsReply = !!participantState && participantState.participant.id === reply.participantId;
        const author = reply.participantId === note.participantId
            ? '<span class="lmx-discussion-author-marker" title="Author of the opening post">Author</span>' : "";
        const rank = reply.isAdvice ? `<span class="lmx-advice-rank" title="Challenge rank when this request opened"
            aria-label="${reply.adviceRank ? `Challenge rank ${reply.adviceRank}` : "Unranked"}">${reply.adviceRank ? `#${reply.adviceRank}` : "Unranked"}</span>` : "";
        const replyAction = participantState && accessToken && !reply.isArchived && !reply.isDeleted
            ? `<button class="lmx-discussion-quiet-action" type="button" ${reply.isAdvice
                ? `data-discussion-reply data-post-participant-id="${escAttr(note.participantId)}" data-post-challenge-day="${note.challengeDay}"
                    data-post-display-name="${escAttr(reply.displayName)}" data-advice-root-id="${escAttr(reply.id)}" aria-expanded="false"`
                : "data-discussion-reply-to"}
                aria-label="Reply to ${escAttr(reply.displayName)}"><i class="fas fa-reply" aria-hidden="true"></i><span>Reply</span></button>` : "";
        const ownerActions = ownsReply && !reply.isDeleted
            ? `<span class="lmx-discussion-reply-owner-actions" aria-label="Reply actions">
                ${reply.isArchived && !reply.isAdvice ? "" : '<button type="button" data-discussion-reply-edit aria-label="Edit reply" aria-expanded="false">Edit</button>'}
                <button type="button" data-discussion-reply-delete aria-label="Delete reply">Delete</button>
            </span>`
            : "";
        const actions = `<div class="lmx-discussion-reply-footer">${replyAction}${discussionCopyLinkHtml(permalink, "reply")}${ownerActions}</div>`;
        const actionsBelow = window.matchMedia(MOBILE_DISCUSSION_ACTIONS_QUERY).matches && !!(replyAction || ownerActions);
        // Keep DOM and keyboard order aligned with the actions' responsive placement.
        return `<article class="lmx-discussion-reply-item${ownsReply ? " is-own" : ""}" tabindex="-1" data-discussion-reply-id="${escAttr(reply.id)}">
            <div class="lmx-discussion-reply-meta">
                <div class="lmx-discussion-reply-byline">
                    ${discussionAuthorHtml(reply.participantId, reply.displayName)}
                    ${rank}
                    ${author}
                    <span class="lmx-discussion-reply-time">${when}${edited}</span>
                    ${reply.replyToId ? reply.replyTo
                        ? `<a class="lmx-discussion-context-link" data-discussion-link href="${escAttr(`${discussionPermalink(note)}/reply/${encodeURIComponent(reply.replyToId)}`)}"
                            title="${escAttr(quote)}" aria-label="In reply to ${escAttr(reply.replyTo.displayName)} — ${escAttr(quote)}">
                            <i class="fas fa-reply" aria-hidden="true"></i><b>${esc(reply.replyTo.displayName)}</b><span>${esc(quote)}</span></a>`
                        : `<span class="lmx-discussion-context-link unavailable"><i class="fas fa-reply" aria-hidden="true"></i>${esc(quote)}</span>` : ""}
                </div>
                ${actionsBelow ? "" : actions}
            </div>
            <p data-discussion-reply-body${isEmojiRemark(reply.body) ? ' class="lmx-emoji-remark"' : ""}>${participantMentionTextHtml(reply.body)}</p>
            ${(reply.images || []).length ? `<div class="lmx-note-photo-grid lmx-reply-photos">${reply.images!.map((image, index) => notePhotoHtml(image, `reply:${reply.id}:${index}`)).join("")}</div>` : ""}
            ${actionsBelow ? actions : ""}
            <div class="lmx-discussion-reply-editor-slot" data-discussion-reply-editor-slot hidden></div>
            <div class="lmx-discussion-reply-status" role="status" aria-live="polite"></div>
        </article>`;
    }

    function discussionCopyLinkHtml(permalink: string, kind: "post" | "reply"): string {
        return `<button class="lmx-discussion-quiet-action lmx-discussion-copy-link" type="button"
            data-discussion-copy-link="${escAttr(permalink)}" aria-label="Copy link to this ${kind}" title="Copy link">
            <i class="fas fa-link" aria-hidden="true"></i></button>`;
    }

    function placeDiscussionCopyFeedback(scope: HTMLElement, feedback: HTMLElement): void {
        const anchor = scope.querySelector(":scope > .lmx-discussion-reply-footer")
            || scope.querySelector(":scope > .lmx-discussion-reply-meta, :scope > .lmx-discussion-post-header");
        if (anchor && anchor.nextElementSibling !== feedback) anchor.after(feedback);
    }

    async function copyDiscussionLink(button: HTMLButtonElement): Promise<void> {
        if (button.getAttribute("aria-busy") === "true") return;
        const url = new URL(button.dataset.discussionCopyLink || "/longevitymaxxing", window.location.origin).href;
        const scope = button.closest<HTMLElement>(".lmx-discussion-reply-item, article[data-discussion-post-participant-id]");
        if (!scope) return;
        let feedback = scope.querySelector<HTMLElement>(":scope > .lmx-discussion-copy-feedback");
        if (!feedback) {
            feedback = document.createElement("div");
            feedback.className = "lmx-discussion-copy-feedback";
            feedback.setAttribute("role", "status");
            placeDiscussionCopyFeedback(scope, feedback);
        }
        feedback.replaceChildren();
        feedback.classList.remove("error");
        const attempt = createDiscussionReplyId();
        button.dataset.discussionCopyAttempt = attempt;
        button.setAttribute("aria-busy", "true");
        button.title = "Copy link";
        const icon = button.querySelector("i")!;
        icon.className = "fas fa-link";
        try {
            if (!navigator.clipboard?.writeText) throw new Error("Clipboard unavailable");
            await navigator.clipboard.writeText(url);
            icon.className = "fas fa-check";
            feedback.textContent = "Link copied.";
            button.title = "Link copied";
            window.setTimeout(() => {
                if (button.dataset.discussionCopyAttempt !== attempt) return;
                icon.className = "fas fa-link";
                button.title = "Copy link";
                feedback.textContent = "";
            }, 2_000);
        } catch {
            feedback.classList.add("error");
            feedback.textContent = "Select and copy this link.";
            const input = document.createElement("input");
            input.type = "text";
            input.readOnly = true;
            input.value = url;
            input.setAttribute("aria-label", "Public discussion link");
            input.addEventListener("focus", () => input.select());
            feedback.append(input);
            if (document.activeElement === button) input.focus();
        } finally {
            button.removeAttribute("aria-busy");
        }
    }

    function discussionAuthorHtml(participantId: string, displayName: string): string {
        const row = challengeParticipants().find(candidate => candidate.participantId === participantId) || null;
        const athleteUrl = String(row?.athleteUrl || "").trim();
        const content = `${discussionAvatarHtml(participantId, displayName, row)}<strong>${esc(displayName)}</strong>`;
        return athleteUrl
            ? `<a class="lmx-discussion-author-identity" href="${escAttr(athleteUrl)}" aria-label="${escAttr(`${displayName}, view athlete profile`)}">${content}</a>`
            : `<span class="lmx-discussion-author-identity">${content}</span>`;
    }

    function discussionAvatarHtml(participantId: string, displayName: string, row: LeaderboardRow | null): string {
        const avatar = participantAvatarDetails(row, displayName);
        const avatarClass = avatar.hasProfileImage
            ? "lmx-discussion-author-avatar"
            : "lmx-discussion-author-avatar placeholder";
        const hydrationAttributes = participantAvatarHydrationAttributes("discussion", participantId, displayName, avatar.hasProfileImage);
        const words = displayName.trim().split(/\s+/);
        const initial = (word: string) => Array.from(word.toLocaleUpperCase())[0] || "";
        const initials = initial(words[0]!) + (words.length > 1 ? initial(words.at(-1)!) : "");
        let hue = 0;
        for (const character of participantId) hue = (hue * 31 + character.charCodeAt(0) * 67) % 360;
        return `<span class="${avatarClass}" ${hydrationAttributes} aria-hidden="${!avatar.hasProfileImage}"
                data-initials="${escAttr(initials || "?")}" style="--avatar-hue:${hue}">
                ${avatar.hasProfileImage ? `<img src="${escAttr(avatar.image)}" alt="${escAttr(avatar.alt)}" loading="lazy" decoding="async">` : ""}
            </span>`;
    }

    function exactDiscussionTime(value: string): string {
        const parsed = new Date(String(value || ""));
        if (!Number.isFinite(parsed.getTime())) return "";
        return parsed.toLocaleString(undefined, {
            year: "numeric", month: "short", day: "numeric",
            hour: "numeric", minute: "2-digit", second: "2-digit", timeZoneName: "short"
        });
    }

    function formatDiscussionTime(value: string, now = Date.now()): string {
        const date = new Date(value);
        if (!Number.isFinite(date.getTime())) return "";
        const elapsed = Math.max(0, now - date.getTime());
        if (date.getTime() <= now + 60_000 && elapsed < 7 * 86_400_000) {
            if (elapsed < 60_000) return "Just now";
            const [unit, size] = elapsed < 3_600_000 ? ["minute", 60_000] as const
                : elapsed < 86_400_000 ? ["hour", 3_600_000] as const : ["day", 86_400_000] as const;
            const amount = Math.floor(elapsed / size);
            return `${amount} ${unit}${amount === 1 ? "" : "s"} ago`;
        }
        return date.toLocaleDateString(undefined, {
            month: "short", day: "numeric", ...(date.getFullYear() !== new Date(now).getFullYear() ? { year: "numeric" } as const : {})
        });
    }

    function discussionTimeHtml(value: string, href: string, label: string): string {
        const exact = exactDiscussionTime(value);
        if (!exact) return "";
        const description = `${label} ${exact}`;
        return `<a class="lmx-discussion-permalink" data-discussion-link href="${escAttr(href)}"
            data-discussion-exact-time="${escAttr(description)}"
            aria-label="${escAttr(`${description}. Link to this ${label === "Posted" ? "reply" : "post"}.`)}">
            <time data-discussion-time datetime="${escAttr(value)}">${esc(formatDiscussionTime(value))}</time></a>`;
    }

    function hasParticipantNoteContent(note: ParticipantNote): boolean {
        return !!note.advice || note?.kind === "participant-joined" || (note?.kind === "announcement" && !!note.announcement) ||
            !!String(note?.note || "").trim() ||
            (Array.isArray(note?.images) && note.images.length > 0);
    }

    function discussionOpeningPostHtml(note: ParticipantNote): string {
        if (note.advice) {
            const advice = note.advice;
            const storyTools = !advice.withdrawn && participantState?.participant.id === note.participantId
                ? `<span class="lmx-advice-story-tools"><button type="button" class="lmx-discussion-quiet-action" data-advice-edit>Edit story</button></span>` : "";
            return `<div class="lmx-advice-story"><p>${advice.withdrawn ? "Advice request withdrawn." : participantMentionTextHtml(advice.story)}</p>${storyTools}</div>
                ${note.note ? `<details class="lmx-advice-context"><summary>Check-in remarks</summary><p>${participantMentionTextHtml(note.note)}</p></details>` : ""}`;
        }
        if (note.kind === "announcement" && note.announcement) {
            const markup = window.CustomEventMarkup;
            const content = String(note.announcement.content || "").split(/\n\s*\n/)
                .filter(paragraph => !/^\s*\[[^\]]+\]\(https:\/\/longevityworldcup\.com\/longevitymaxxing\/?\)\s*$/i.test(paragraph))
                .map(paragraph => `<p>${markup ? markup.renderMarkupWithBreaks(paragraph) : esc(paragraph)}</p>`).join("");
            return `<div class="lmx-announcement-content">${content}</div>`;
        }
        if (note.kind === "participant-joined")
            return `<p>Joined the Longevitymaxxing Challenge.</p>`;
        const noteText = String(note.note || "").trim();
        const size = isEmojiRemark(noteText) ? ' class="lmx-emoji-remark"'
            : noteText.length <= 80 && !note.images?.length && !/\n|https?:|www\./i.test(noteText) ? ' class="lmx-short-remark"' : "";
        return noteText ? `<p${size}>${participantMentionTextHtml(noteText)}</p>` : "";
    }

    /** Up to six emoji, with or without the people they are for. */
    function isEmojiRemark(text: string): boolean {
        if (!/\p{Extended_Pictographic}|\p{Regional_Indicator}/u.test(text)) return false;
        let remark = "";
        let cursor = 0;
        for (const mention of findParticipantMentions(text, challengeParticipants())) {
            remark += text.slice(cursor, mention.start);
            cursor = mention.end;
        }
        remark = (remark + text.slice(cursor)).replace(/\s+/g, "");
        const emoji = remark.match(/(?:\p{Extended_Pictographic}(?:\ufe0f|\p{Emoji_Modifier})?(?:\u200d\p{Extended_Pictographic}(?:\ufe0f|\p{Emoji_Modifier})?)*|\p{Regional_Indicator}{2})/gu);
        return !!emoji && emoji.length <= 6 && emoji.join("") === remark;
    }

    function photoName(image: CheckInImage): string {
        return image.url.split(/[?#]/, 1)[0]?.split("/").pop() || "";
    }

    function editableSavedPhotosHtml(images: CheckInImage[], key: string, removedNames: string[] = []): string {
        if (!images.length) return "";
        return `<div class="lmx-note-photo-grid saved" aria-label="Saved discussion photos">${images.map((image, index) => {
            const name = photoName(image);
            const removed = removedNames.includes(name);
            const label = `${removed ? "Undo removal of" : "Remove"} photo ${index + 1}`;
            return `<div class="lmx-saved-photo" data-saved-photo="${escAttr(name)}"${removed ? " data-removed" : ""}>
                ${notePhotoHtml(image, `${key}-${index}`)}
                <button type="button" class="lmx-note-photo-remove" data-toggle-photo aria-label="${label}" title="${label}">
                    <i class="fas ${removed ? "fa-rotate-left" : "fa-xmark"}" aria-hidden="true"></i>
                </button>
            </div>`;
        }).join("")}</div>`;
    }

    function removedPhotoNames(root: HTMLElement): string[] {
        return Array.from(root.querySelectorAll<HTMLElement>("[data-saved-photo][data-removed]"), photo => photo.dataset.savedPhoto!);
    }

    function setPhotoRemoved(photo: HTMLElement, removed: boolean): void {
        photo.toggleAttribute("data-removed", removed);
        const button = photo.querySelector<HTMLButtonElement>("[data-toggle-photo]")!;
        const index = Array.from(photo.parentElement!.children).indexOf(photo) + 1;
        button.title = `${removed ? "Undo removal of" : "Remove"} photo ${index}`;
        button.setAttribute("aria-label", button.title);
        button.querySelector("i")!.className = `fas ${removed ? "fa-rotate-left" : "fa-xmark"}`;
    }

    function wireSavedPhotoButtons(root: HTMLElement, changed: () => void): void {
        root.querySelectorAll<HTMLButtonElement>("[data-toggle-photo]").forEach(button => {
            const photo = button.closest<HTMLElement>("[data-saved-photo]")!;
            button.addEventListener("click", () => {
                setPhotoRemoved(photo, !photo.hasAttribute("data-removed"));
                changed();
            });
        });
    }

    function checkInPhotoSlots(form: HTMLFormElement): number {
        return MAX_NOTE_PHOTOS - form.querySelectorAll("[data-saved-photo]:not([data-removed])").length;
    }

    function updatePhotoPickerControls(form: HTMLFormElement, saving: boolean): void {
        const full = getPendingNotePhotos(form).length >= checkInPhotoSlots(form);
        form.querySelectorAll<HTMLButtonElement | HTMLInputElement>("[data-removed] [data-toggle-photo], [data-photo-button], [data-note-photos]")
            .forEach(control => { control.disabled = saving || full; });
    }

    function notePhotoPickerHtml(id: string, full: boolean, inputId = `${id}-photos`): string {
        return `<button class="lmx-discussion-quiet-action lmx-discussion-add-photo" type="button" data-photo-button
            title="Add photos (or paste or drop an image)" aria-label="Add photos" aria-describedby="${id}-photo-count"${full ? " disabled" : ""}>
            <i class="fas fa-image" aria-hidden="true"></i></button>
            <input id="${inputId}" type="file" accept="image/*,.heic,.heif" multiple data-note-photos hidden${full ? " disabled" : ""}>
            <span id="${id}-photo-count" data-photo-count hidden></span>`;
    }

    function wireNotePhotoPicker(form: HTMLFormElement, changed: () => void, enabled: () => boolean): void {
        const refresh = () => { renderSelectedNotePhotoPreviews(form, changed); changed(); };
        const add = (files: File[]) => {
            if (!enabled()) return;
            const active = document.activeElement;
            setPendingNotePhotos(form, files);
            refresh();
            if (active?.matches("[data-photo-button]:disabled")) focusPhotoAction(form);
        };
        wireSavedPhotoButtons(form, refresh);
        const input = form.querySelector<HTMLInputElement>("[data-note-photos]");
        if (input) {
            form.querySelector("[data-photo-button]")?.addEventListener("click", () => input.click());
            input.addEventListener("change", () => { add(Array.from(input.files || [])); input.value = ""; });
        }
        wireDiscussionPhotoTransfer(form, add, enabled);
        refresh();
    }

    function notePhotoHtml(image: CheckInImage, key: string): string {
        const url = String(image && image.url || "").trim();
        if (!url) return "";
        const width = Number(image.width) || "";
        const height = Number(image.height) || "";
        const ratio = width && height ? ` style="--photo-ratio: ${(width / height).toFixed(4)}"` : "";
        return `<button class="lmx-note-photo" type="button"${ratio} data-photo-src="${escAttr(url)}" data-photo-key="${escAttr(key)}" aria-label="Open discussion photo">
            <img src="${escAttr(url)}" alt="" loading="lazy" decoding="async" width="${escAttr(width)}" height="${escAttr(height)}" data-photo-key="${escAttr(key)}">
        </button>`;
    }

    function wireNotePhotoViewer(): void {
        document.addEventListener("error", event => {
            const image = event.target;
            if (!(image instanceof HTMLImageElement)) return;
            const video = image.closest<HTMLAnchorElement>(".lmx-discussion-video");
            if (video) {
                video.classList.add("has-error");
                return;
            }
            const photo = image.closest<HTMLButtonElement>("button.lmx-note-photo");
            if (photo) {
                photo.classList.add("has-error");
                photo.setAttribute("aria-label", "Retry discussion photo");
                return;
            }
            const avatar = image.closest<HTMLElement>("[data-lmx-participant-avatar]");
            if (!avatar) return;
            if (image.dataset.fallback || avatar.dataset.lmxParticipantAvatar === "mention") {
                avatar.textContent = (avatar.dataset.displayName || "Participant").slice(0, 1).toLocaleUpperCase();
                avatar.classList.add("fallback");
            } else {
                image.dataset.fallback = "true";
                image.alt = "";
                avatar.classList.add("placeholder");
                avatar.dataset.lwcImageRole = "illustration";
                image.src = ATHLETE_PLACEHOLDER_IMAGE;
            }
        }, true);
        document.addEventListener("click", event => {
            if (!(event.target instanceof Element)) return;
            const trigger = event.target.closest<HTMLButtonElement>("button.lmx-note-photo[data-photo-src]");
            if (!trigger) return;
            openNotePhotoViewer(trigger);
        });

        window.addEventListener("popstate", event => {
            const source = notePhotoViewerHistorySource(event.state);
            const dialog = document.querySelector<HTMLDialogElement>(".lwc-viewer");
            const isOpen = !!dialog?.open;
            if (!source) {
                if (isOpen) window.LwcImageViewer?.close(true);
                return;
            }

            const trigger = Array.from(document.querySelectorAll<HTMLButtonElement>("button.lmx-note-photo[data-photo-src]"))
                .find(button => button.dataset.photoSrc === source);
            if (trigger) {
                openNotePhotoViewer(trigger, { pushHistory: false });
            } else if (isOpen) {
                window.LwcImageViewer?.close(true);
            }
        });
    }

    function openNotePhotoViewer(trigger: HTMLButtonElement, settings: { pushHistory?: boolean } = {}): void {
        const editing = ".lmx-note-photo-field, [data-discussion-draft], .lmx-post-editor";
        const editor = trigger.closest<HTMLElement>(editing);
        const gallery = editor || trigger.closest<HTMLElement>(".lmx-notes") || trigger.parentElement;
        const buttons = gallery ? Array.from(gallery.querySelectorAll<HTMLButtonElement>("button.lmx-note-photo[data-photo-src]"))
            .filter(button => button.closest(editing) === editor && button.getClientRects().length > 0) : [trigger];
        const images = buttons.map(button => button.querySelector<HTMLImageElement>('img'))
            .filter((image): image is HTMLImageElement => !!image);
        const image = trigger.querySelector<HTMLImageElement>('img');
        if (!image) return;
        void window.LwcImageViewer?.open(image, {
            images, kind: 'photo',
            pushHistory: settings.pushHistory !== false,
            ownsHistory: state => !!notePhotoViewerHistorySource(state),
            historyState: image => ({ lmxNotePhotoViewer: { source: image.closest<HTMLButtonElement>('[data-photo-src]')?.dataset.photoSrc || image.src } }),
            onLoad(loaded) {
                const button = loaded.closest<HTMLButtonElement>('button.lmx-note-photo');
                if (!button) return;
                if (button.classList.contains('has-error')) {
                    button.classList.remove('has-error');
                    button.setAttribute('aria-label', button.classList.contains('is-local-photo') ? `Preview ${button.title}` : 'Open discussion photo');
                }
                if (!loaded.naturalWidth) loaded.src = button.dataset.photoSrc || loaded.src;
            }
        });
    }

    function notePhotoViewerHistorySource(state: unknown): string {
        if (!state || typeof state !== "object" || !("lmxNotePhotoViewer" in state)) return "";
        const viewerState = (state as { lmxNotePhotoViewer?: unknown }).lmxNotePhotoViewer;
        if (!viewerState || typeof viewerState !== "object" || !("source" in viewerState)) return "";
        return typeof (viewerState as { source?: unknown }).source === "string"
            ? String((viewerState as { source: string }).source || "").trim()
            : "";
    }

    function setPendingNotePhotos(form: HTMLFormElement, files: File[]): void {
        const key = checkInDayKey(form);
        if (checkInSaving?.key === key) return;
        const slots = checkInPhotoSlots(form);
        const { photos, feedback: message } = selectDiscussionPhotos(getPendingNotePhotos(form), files, slots);
        if (photos.length) pendingNotePhotos.set(key, photos);
        else pendingNotePhotos.delete(key);
        const feedback = form.querySelector<HTMLElement>("[data-photo-feedback]");
        if (feedback) feedback.textContent = message;
    }

    function isDiscussionPhoto(file: File): boolean {
        return /^image\//i.test(file.type) || /\.(heic|heif)$/i.test(file.name) ||
            (!file.type && /\.(png|jpe?g|webp|gif|avif|bmp)$/i.test(file.name));
    }

    function selectDiscussionPhotos(current: File[], files: File[], slots: number): { photos: File[]; feedback: string } {
        const photos = [...current];
        let unsupported = 0;
        let duplicates = 0;
        let excess = 0;
        let tooLarge = 0;
        for (const file of files) {
            if (!isDiscussionPhoto(file) || !file.size) {
                unsupported++;
            } else if (file.size > 32 * 1024 * 1024) {
                tooLarge++;
            } else if (photos.some(photo => photo.name === file.name && photo.size === file.size && photo.lastModified === file.lastModified && photo.type === file.type)) {
                duplicates++;
            } else if (photos.length >= slots) {
                excess++;
            } else {
                photos.push(file);
            }
        }

        return { photos, feedback: [
            unsupported ? `${unsupported} unsupported ${unsupported === 1 ? "file" : "files"} skipped. Choose images.` : "",
            tooLarge ? `${tooLarge} ${tooLarge === 1 ? "photo exceeds" : "photos exceed"} 32 MB. Choose smaller images.` : "",
            duplicates ? `${duplicates} ${duplicates === 1 ? "photo" : "photos"} already selected.` : "",
            excess ? `${MAX_NOTE_PHOTOS} photos maximum. ${excess} ${excess === 1 ? "photo" : "photos"} not added.` : ""
        ].filter(Boolean).join(" ") };
    }

    function wireDiscussionPhotoTransfer(area: HTMLElement, add: (files: File[]) => void, enabled: () => boolean): void {
        area.addEventListener("paste", event => {
            const files = Array.from(event.clipboardData?.files || []).filter(isDiscussionPhoto);
            if (!files.length) return;
            event.preventDefault();
            if (enabled()) add(files);
        });
        let depth = 0;
        const clear = () => { depth = 0; area.classList.remove("is-photo-drop-target"); };
        area.addEventListener("dragenter", event => {
            if (!event.dataTransfer?.types.includes("Files")) return;
            event.preventDefault();
            depth++;
            if (enabled()) area.classList.add("is-photo-drop-target");
        });
        area.addEventListener("dragover", event => {
            if (!event.dataTransfer?.types.includes("Files")) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = enabled() ? "copy" : "none";
        });
        area.addEventListener("dragleave", () => { if (--depth <= 0) clear(); });
        area.addEventListener("drop", event => {
            clear();
            if (!event.dataTransfer?.types.includes("Files")) return;
            event.preventDefault();
            if (enabled()) add(Array.from(event.dataTransfer.files));
        });
        area.addEventListener("dragend", clear);
    }

    function removePendingNotePhoto(form: HTMLFormElement, index: number, changed: () => void): void {
        const key = checkInDayKey(form);
        if (checkInSaving?.key === key) return;
        const photos = getPendingNotePhotos(form).filter((_, photoIndex) => photoIndex !== index);
        if (photos.length) pendingNotePhotos.set(key, photos);
        else pendingNotePhotos.delete(key);
        const input = form.querySelector<HTMLInputElement>("input[data-note-photos]");
        if (input && !photos.length) input.value = "";
        const feedback = form.querySelector<HTMLElement>("[data-photo-feedback]");
        if (feedback) feedback.textContent = "";
        renderSelectedNotePhotoPreviews(form, changed);
        changed();
        focusPhotoAction(form, index);
    }

    // A full picker disables Add. Keep focus within this composer, as on removal.
    function focusPhotoAction(composer: HTMLElement, index = MAX_NOTE_PHOTOS): void {
        const remaining = composer.querySelectorAll<HTMLButtonElement>("[data-remove-photo], [data-remove-reply-photo]");
        const target = remaining[Math.min(index, remaining.length - 1)] || composer.querySelector<HTMLButtonElement>(".lmx-discussion-add-photo");
        target?.focus();
    }

    function renderSelectedNotePhotoPreviews(form: HTMLFormElement, changed = () => updateCheckInSaveState(form)): void {
        const previews = form.querySelector("[data-photo-previews]");
        const count = form.querySelector("[data-photo-count]");
        if (!previews) return;

        const key = checkInDayKey(form);
        const photos = getPendingNotePhotos(form);
        const slots = checkInPhotoSlots(form);
        const items = renderPendingPhotoPreviews(previews, photos, pendingNotePreviews.get(key),
            "data-remove-photo", index => removePendingNotePhoto(form, index, changed));
        if (items.length) pendingNotePreviews.set(key, items);
        else pendingNotePreviews.delete(key);

        if (count) {
            const remaining = Math.max(0, slots - photos.length);
            const capacity = `${remaining} ${remaining === 1 ? "slot" : "slots"} left`;
            count.textContent = photos.length
                ? `${photos.length} selected · ${capacity}`
                : (slots <= 0 ? "Photo limit reached" : capacity);
            const button = form.querySelector<HTMLButtonElement>("[data-photo-button]");
            if (button) button.title = `Add photos (or paste or drop an image) · ${count.textContent}`;
        }
    }

    function clearPendingNotePhotos(key: string): void {
        clearPendingNotePreviews(key);
        pendingNotePhotos.delete(key);
    }

    function disposePhotoPreview(item: PendingPhotoPreview): void {
        item.figure.remove();
        if (item.url) URL.revokeObjectURL(item.url);
    }

    function clearPendingNotePreviews(key: string): void {
        pendingNotePreviews.get(key)?.forEach(disposePhotoPreview);
        pendingNotePreviews.delete(key);
    }

    function getPendingNotePhotos(form: HTMLFormElement): File[] {
        return pendingNotePhotos.get(checkInDayKey(form)) || [];
    }

    function checkInDayKey(form: HTMLFormElement): string {
        return form.dataset.draftKey || "";
    }

    function checkInDraftKey(day: EligibleDay, participantId = participantState?.participant.id || ""): string {
        return `${participantId}:${day.date}:${day.challengeDay}`;
    }

    function emptyCheckInHtml() {
        if (!participantState) return "";
        const phase = participantState.public.phase;

        if (phase === "signup" || phase === "roster") {
            const firstOpen = datePlusDays(participantState.public.startDate, 1);
            return `<div class="lmx-empty-state">
                <i class="fas fa-circle-check" aria-hidden="true"></i>
                <strong>You're in.</strong>
                <span>Your first check-in email arrives ${esc(formatDateLabel(firstOpen))}. Nothing is due before then.</span>
            </div>`;
        }

        return `<div class="lmx-empty-state compact">
            <i class="fas fa-circle-check" aria-hidden="true"></i>
            <strong>Nothing due.</strong>
        </div>`;
    }

    function getAdviceCheckInBeingCorrected(): EligibleDay | null {
        const editing = adviceCheckInEditing;
        if (!editing || participantState?.participant.id !== editing.participantId ||
            participantState.pendingAdvicePrompt?.id !== editing.adviceId) return null;
        return participantState.eligibleDays.find(day => day.challengeDay === editing.challengeDay && day.existing) ?? null;
    }

    function changeAdviceCheckInScores(): void {
        const state = participantState;
        const prompt = state?.pendingAdvicePrompt;
        if (!state || !prompt || adviceStorySaving || checkInSaving || adviceStoryDraft?.id !== prompt.id ||
            !state.eligibleDays.some(day => day.challengeDay === prompt.challengeDay && day.existing)) return;
        adviceCheckInEditing = { participantId: state.participant.id, adviceId: prompt.id, challengeDay: prompt.challengeDay };
        selectedCheckInDay = prompt.challengeDay;
        participantActiveTab = "checkin";
        participantTabManual = true;
        checkInDialogDismissed = false;
        (document.getElementById("lmxAdviceStoryDialog") as HTMLDialogElement | null)?.close();
        renderAll();
    }

    function syncAdvicePrompt(): void {
        const prompt = participantState?.pendingAdvicePrompt;
        let dialog = document.getElementById("lmxAdviceStoryDialog") as HTMLDialogElement | null;
        if (getAdviceCheckInBeingCorrected()) { if (dialog?.open) dialog.close(); return; }
        adviceCheckInEditing = null;
        if (!prompt || !participantState) { if (dialog?.open) dialog.close(); return; }
        if (!dialog) {
            dialog = document.createElement("dialog");
            dialog.id = "lmxAdviceStoryDialog";
            dialog.className = "lmx-advice-story-dialog";
            dialog.setAttribute("aria-labelledby", "lmxAdviceStoryHeading");
            dialog.innerHTML = `<form>
                <h2 id="lmxAdviceStoryHeading">This is unusual for you. What’s the story?</h2>
                <div class="lmx-advice-story-input">
                    <textarea id="lmxAdviceStory" rows="6" placeholder="Writing helps process it." aria-labelledby="lmxAdviceStoryHeading" aria-describedby="lmxAdviceStoryCount"></textarea>
                    <span id="lmxAdviceStoryCount" class="lmx-advice-story-count"></span>
                </div>
                <p class="lmx-status error" role="status" aria-live="polite"></p>
                <div class="lmx-advice-story-actions">
                    <button class="lmx-discussion-quiet-action" type="button" data-advice-change-scores><i class="fas fa-arrow-left" aria-hidden="true"></i>Back</button>
                    <button class="lmx-button" type="submit">Post</button>
                </div>
            </form>`;
            document.body.append(dialog);
            const textarea = dialog.querySelector<HTMLTextAreaElement>("textarea")!;
            textarea.addEventListener("input", () => {
                if (!adviceStoryDraft) return;
                adviceStoryDraft.body = textarea.value;
                try { sessionStorage.setItem(adviceStoryStorageKey(adviceStoryDraft.id), textarea.value); } catch { /* Retain the in-memory draft. */ }
                updateAdviceStoryControls();
            });
            dialog.querySelector("form")!.addEventListener("submit", event => { event.preventDefault(); void finishAdviceStory(true); });
            dialog.querySelector<HTMLButtonElement>("[data-advice-change-scores]")!.addEventListener("click", changeAdviceCheckInScores);
            dialog.addEventListener("keydown", wrapDialogTab);
            dialog.addEventListener("cancel", event => { event.preventDefault(); if (!adviceStorySaving) void finishAdviceStory(false); });
        }
        if (adviceStoryDraft?.id !== prompt.id) {
            let body = prompt.checkInNote ?? "";
            try { body = sessionStorage.getItem(adviceStoryStorageKey(prompt.id)) ?? body; } catch { /* Storage can be unavailable. */ }
            adviceStoryDraft = { id: prompt.id, body };
            dialog.querySelector<HTMLTextAreaElement>("textarea")!.value = body;
            dialog.querySelector<HTMLElement>(".lmx-status")!.textContent = "";
        }
        dialog.setAttribute("aria-description", `Day ${prompt.challengeDay} · ${formatDateLabel(prompt.date)}`);
        updateAdviceStoryControls();
        if (!dialog.open) dialog.showModal();
    }

    function adviceStoryStorageKey(id: string): string {
        return `lmx-advice-story:${participantState?.participant.id || ""}:${id}`;
    }

    function updateAdviceStoryControls(): void {
        const dialog = document.getElementById("lmxAdviceStoryDialog");
        const prompt = participantState?.pendingAdvicePrompt;
        if (!dialog) return;
        const submit = dialog.querySelector<HTMLButtonElement>("[type=submit]")!;
        const changeScores = dialog.querySelector<HTMLButtonElement>("[data-advice-change-scores]")!;
        changeScores.hidden = !prompt || adviceStoryDraft?.id !== prompt.id ||
            !participantState?.eligibleDays.some(day => day.challengeDay === prompt.challengeDay && day.existing);
        changeScores.disabled = adviceStorySaving;
        submit.disabled = adviceStorySaving;
        dialog.querySelector<HTMLTextAreaElement>("textarea")!.readOnly = adviceStorySaving;
        if (dialog.getAttribute("aria-busy") !== String(adviceStorySaving)) dialog.setAttribute("aria-busy", String(adviceStorySaving));
        if (!prompt || adviceStoryDraft?.id !== prompt.id) {
            submit.textContent = prompt ? "Continue" : "Close";
            return;
        }
        updateControlText(submit, "Post");
        const overLimit = updateAdviceStoryCount(dialog.querySelector<HTMLTextAreaElement>("textarea")!,
            dialog.querySelector<HTMLElement>("#lmxAdviceStoryCount")!, prompt.characterLimit);
        submit.disabled = adviceStorySaving || !adviceStoryDraft?.body.trim() || overLimit;
    }

    function updateAdviceStoryCount(textarea: HTMLTextAreaElement, count: HTMLElement, allowance?: number): boolean {
        const limit = Math.max(2000, allowance ?? discussionCharacterLimit());
        const length = textarea.value.trim().length;
        const over = Math.max(0, length - limit);
        updateControlText(count, over ? `${over} over` : `${length}/${limit}`);
        count.setAttribute("aria-label", over ? `${over} characters over the limit` : `${length} of ${limit} characters`);
        count.classList.toggle("over-limit", over > 0);
        if (textarea.getAttribute("aria-invalid") !== String(over > 0)) textarea.setAttribute("aria-invalid", String(over > 0));
        return over > 0;
    }

    async function finishAdviceStory(publish: boolean): Promise<void> {
        const prompt = participantState?.pendingAdvicePrompt;
        const token = accessToken;
        const dialog = document.getElementById("lmxAdviceStoryDialog") as HTMLDialogElement | null;
        if (!token || !dialog || adviceStorySaving) return;
        if (!prompt) {
            if (adviceStoryDraft) try { sessionStorage.removeItem(adviceStoryStorageKey(adviceStoryDraft.id)); } catch { /* Nothing to clear. */ }
            adviceStoryDraft = null;
            dialog.close();
            renderAll();
            return;
        }
        if (adviceStoryDraft?.id !== prompt.id) {
            syncAdvicePrompt();
            return;
        }
        adviceStorySaving = true;
        updateAdviceStoryControls();
        const status = dialog.querySelector<HTMLElement>(".lmx-status")!;
        status.textContent = "";
        try {
            const result = await postJson(`${API}/advice/${publish ? "publish" : "dismiss"}`, {
                accessToken: token, adviceId: prompt.id, version: prompt.version,
                ...(publish ? { story: adviceStoryDraft?.body || "" } : {})
            });
            if (accessToken !== token) return;
            if (result.participant.id !== participantState?.participant.id || result.pendingAdvicePrompt?.id === prompt.id) {
                throw new Error("Couldn’t confirm the change.");
            }
            try { sessionStorage.removeItem(adviceStoryStorageKey(prompt.id)); } catch { /* Nothing to clear. */ }
            adviceStoryDraft = null;
            dialog.close();
            acceptParticipantState(result);
            const next = getPendingCheckInDays(result).sort((a, b) => a.challengeDay - b.challengeDay)[0];
            if (next) selectedCheckInDay = next.challengeDay;
            renderAll();
            if (publish) {
                const hash = new URL(discussionPermalink({ participantId: result.participant.id, challengeDay: prompt.challengeDay }), location.origin).hash;
                history.replaceState(history.state, "", `${location.pathname}${location.search}${hash}`);
                void navigateDiscussion(hash);
            } else if (!next) document.getElementById("lmxCheckinTab")?.focus({ preventScroll: true });
        } catch (error) {
            if (hasProperties(error, "status") && error.status === 409) {
                try {
                    const refreshed = await postJson(`${API}/participant`, { token });
                    if (accessToken === token) acceptParticipantState(refreshed);
                    if (!refreshed.pendingAdvicePrompt || refreshed.pendingAdvicePrompt.id !== prompt.id) {
                        status.textContent = "This request was handled in another tab. You can copy your unpublished story before continuing.";
                        return;
                    }
                } catch { /* Leave the draft recoverable if refreshing fails. */ }
            }
            status.textContent = `${messageOf(error)} Your story is kept. Retry when you're ready.`;
        } finally {
            adviceStorySaving = false;
            updateAdviceStoryControls();
        }
    }

    function selectQuoteBucket(draft: CompleteCheckInFormDraft): QuoteBucket | null {
        const values = QUESTIONS.map(question => ({
            key: question.key,
            value: clampHabitValue(draft?.[question.key])
        }));
        if (values.every(item => item.value === 2)) return null;

        const minValue = Math.min(...values.map(item => item.value));
        const worst = values.filter(item => item.value === minValue);
        const soleWorst = worst[0];
        return worst.length === 1 && soleWorst ? soleWorst.key : "mindset";
    }

    function pickQuote(bucket: QuoteBucket): ChallengeQuote {
        const quotes = LMX_QUOTES[bucket];
        const key = "lmxQuotes." + bucket;
        // Remember only positions in this topic's rotation, never answers or dates.
        // Keep the same behavior within this page if storage is unavailable.
        const seen = quoteHistory.get(bucket) ?? new Set(safeStorageGet(key)?.split(",").map(Number));
        let options = quotes.map((_, index) => index).filter(index => !seen.has(index));
        if (!options.length) {
            seen.clear();
            options = quotes.map((_, index) => index);
        }
        const otherAthletes = options.filter(index => quotes[index]?.athleteSlug !== lastQuoteAthlete);
        const choices = otherAthletes.length ? otherAthletes : options;
        const index = choices[Math.floor(Math.random() * choices.length)]!;
        const quote = quotes[index]!;
        seen.add(index);
        quoteHistory.set(bucket, seen);
        safeStorageSet(key, [...seen].join(","));
        lastQuoteAthlete = quote.athleteSlug;
        safeStorageSet("lmxLastQuoteAthlete", lastQuoteAthlete);
        return quote;
    }

    function quoteSourceLabel(quote: ChallengeQuote): string {
        if (quote.kind === "watch") {
            if (quote.format === "panel") return "Watch panel";
            return quote.format === "interview" ? "Watch interview" : "Watch video";
        }
        if (quote.kind === "listen") return "Listen to episode";
        if (quote.format === "protocol") return "Read routine";
        return quote.format === "interview" ? "Read interview" : "Read article";
    }

    async function showRandomCheckInQuote(bucket: QuoteBucket): Promise<void> {
        closeCheckInDialog(false, false);
        const quote = pickQuote(bucket);
        const dialog = ensureCheckInQuoteDialog();
        const text = requiredElement("lmxQuoteDialogText", HTMLQuoteElement);
        const athlete = requiredElement("lmxQuoteDialogAthlete", HTMLAnchorElement);
        const link = requiredElement("lmxQuoteDialogLink", HTMLAnchorElement);
        activeQuote = quote;
        dialog.dataset.quoteBucket = bucket;
        const icon = QUESTIONS.find(question => question.key === bucket)?.icon ?? "fa-brain";
        requiredElement("lmxQuoteDialogContext", HTMLElement).innerHTML =
            `<i class="fas ${icon}" aria-hidden="true"></i><span>${esc(quote.context)}</span>`;
        text.textContent = quote.text;
        text.cite = quote.sourceUrl;
        athlete.href = "/athlete/" + quote.athleteSlug;
        athlete.textContent = quote.athleteName;
        link.href = quote.sourceUrl;
        const label = quoteSourceLabel(quote);
        requiredElement("lmxQuoteDialogLinkLabel", HTMLElement).textContent = label;
        link.setAttribute("aria-label", `${label} on ${quote.sourceName}`);
        link.title = quote.sourceName;
        updateQuoteAthlete(quote);
        document.body.classList.add("lmx-quote-open");
        dialog.hidden = false;
        dialog.showModal();
        requiredElement("lmxQuoteDialogMain", HTMLElement).scrollTop = 0;

        if (athleteDirectoryState !== "ready") {
            await loadAthleteDirectory();
            if (activeQuote === quote) updateQuoteAthlete(quote);
        }
    }

    function updateQuoteAthlete(quote: ChallengeQuote): void {
        const athlete = quoteAthleteResults.find(row => row.slug === quote.athleteSlug);
        const rank = computeQuoteAthleteBestRank(athlete ?? null);
        requiredElement("lmxQuoteDialogRank", HTMLElement).textContent = formatQuoteRankText(rank);
        const portrait = requiredElement("lmxQuoteDialogPortrait", HTMLElement);
        const thumbnail = athleteDirectory.find(row => row.slug === quote.athleteSlug)?.profilePic;
        const compact = window.matchMedia("(max-width: 44rem), (max-height: 28rem)").matches;
        const image = compact && thumbnail ? thumbnail : athlete?.profilePic || thumbnail;
        const hasImage = image && !isPlaceholderProfileImage(image);
        portrait.dataset.lwcImageRole = hasImage ? "athlete" : "illustration";
        portrait.dataset.athleteName = quote.athleteName;
        replaceAvatarContents(portrait, hasImage ? image : ATHLETE_PLACEHOLDER_IMAGE, hasImage ? `${quote.athleteName} profile picture` : "");
    }

    function ensureCheckInQuoteDialog(): HTMLDialogElement {
        const existing = optionalElement("lmxQuoteDialog", HTMLDialogElement);
        if (existing) return existing;

        document.body.insertAdjacentHTML("beforeend", `
            <dialog id="lmxQuoteDialog" class="lmx-quote-dialog" aria-labelledby="lmxQuoteDialogContext" aria-describedby="lmxQuoteDialogText lmxQuoteDialogSource">
                <div class="lmx-quote-dialog-card">
                    <div id="lmxQuoteDialogMain" class="lmx-quote-dialog-main">
                        <div id="lmxQuoteDialogContext" class="lmx-quote-context"></div>
                        <blockquote id="lmxQuoteDialogText"></blockquote>
                        <div id="lmxQuoteDialogSource" class="lmx-quote-source">
                            <div id="lmxQuoteDialogPortrait" class="lmx-quote-portrait" aria-hidden="true"></div>
                            <div class="lmx-quote-athlete">
                                <a id="lmxQuoteDialogAthlete" target="_blank" rel="noopener noreferrer"></a>
                                <span id="lmxQuoteDialogRank" class="lmx-quote-rank"></span>
                            </div>
                        </div>
                    </div>
                    <div class="lmx-quote-dialog-actions">
                        <a id="lmxQuoteDialogLink" class="lmx-quote-link" target="_blank" rel="noopener noreferrer">
                            <span id="lmxQuoteDialogLinkLabel"></span>
                            <i class="fas fa-external-link-alt" aria-hidden="true"></i>
                        </a>
                        <button id="lmxQuoteDialogOk" class="lmx-button" type="button" autofocus>
                            <i class="fas fa-check" aria-hidden="true"></i>
                            <span>OK</span>
                        </button>
                    </div>
                </div>
            </dialog>`);
        const dialog = requiredElement("lmxQuoteDialog", HTMLDialogElement);
        function closeQuote(): void {
            activeQuote = null;
            dialog.close();
            dialog.hidden = true;
            document.body.classList.remove("lmx-quote-open");
            // The submit button was replaced when the saved check-in rendered.
            document.querySelector<HTMLElement>('#lmxParticipantTabs [aria-selected="true"]')?.focus({ preventScroll: true });
            // A profile link opens the shared athlete dialog in this same click.
            // Let it take focus before resuming any remaining catch-up days.
            queueMicrotask(syncCheckInDialog);
        }
        requiredButton("lmxQuoteDialogOk").addEventListener("click", closeQuote);
        dialog.addEventListener("keydown", wrapDialogTab);
        dialog.addEventListener("cancel", event => {
            event.preventDefault();
            closeQuote();
        });
        dialog.addEventListener("lwc:athlete-dialog-before-open", () => {
            closeQuote();
            // A fading link still has a layout box. The profile must return
            // to the selected tab instead of remembering this outgoing link.
            dialog.remove();
        });
        return dialog;
    }

    function wrapDialogTab(event: KeyboardEvent): void {
        const dialog = event.currentTarget;
        if (event.key !== "Tab" || event.defaultPrevented || !(dialog instanceof HTMLElement)) return;
        const focusable = Array.from(dialog.querySelectorAll<HTMLElement>("a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])"))
            .filter(element => element.offsetParent !== null);
        const first = focusable[0];
        const last = focusable.at(-1);
        if (focusable.length && document.activeElement !== (event.shiftKey ? first : last)) return;
        event.preventDefault();
        (event.shiftKey ? last : first)?.focus();
    }

    function formatQuoteRankText(bestRank: QuoteRankCandidateInput | null): string {
        if (!bestRank) return "";
        const rank = toFiniteNumber(bestRank.rank);
        if (rank === null) return "";
        const label = String(bestRank.leagueLabel || bestRank.leagueName || "Ultimate League").trim();
        return `#${Math.trunc(rank)} in ${label || "Ultimate League"}`;
    }

    async function submitCheckIn(form: HTMLFormElement): Promise<void> {
        if (!accessToken || checkInSaving) return;
        const key = checkInDayKey(form);
        const submittedDay = participantState?.eligibleDays.find(day => checkInDraftKey(day) === key);
        if (!participantState || !submittedDay) {
            renderAll();
            return;
        }
        const currentAccessToken = accessToken;
        const currentParticipantId = participantState.participant.id;
        let responseGeneration = stateAcceptanceGeneration;
        const draft = collectCheckInDraft(form);
        if (!checkInEdits(form, draft) && !checkInErrors.has(key)) return;
        if (!isCompleteCheckInDraft(draft)) {
            updateCheckInSaveState(form);
            const unanswered = Array.from(form.querySelectorAll(".lmx-question"))
                .find(question => !question.querySelector(".lmx-answer-input:checked"));
            unanswered?.querySelector<HTMLInputElement>(".lmx-answer-input")?.focus();
            return;
        }
        const note = draft.note.trim();
        if (note.length > checkInCharacterLimit(form)) {
            updateCheckInSaveState(form);
            form.querySelector<HTMLTextAreaElement>("textarea")?.focus();
            return;
        }
        const values = JSON.stringify({ ...draft, note });
        checkInSaving = { key, day: Number(form.dataset.day) };
        checkInErrors.delete(key);
        // Optimistic: the day reads as saved and lands on the dashboard and board at once.
        optimisticCheckIn = {
            participantId: currentParticipantId,
            challengeDay: Number(form.dataset.day),
            date: submittedDay.date,
            values: { sleep: draft.sleep, exercise: draft.exercise, nutrition: draft.nutrition, vices: draft.vices }
        };
        updateCheckInSaveState(form);
        playCheckInMoment(form, "saved");
        renderCheckInEcho();
        let rolledBack = false;
        try {
            const habitsChanged = QUESTIONS.some(question => submittedDay.existing?.[question.key] !== draft[question.key]);
            const quoteBucket = habitsChanged ? selectQuoteBucket(draft) : null;
            const notePhotos = getPendingNotePhotos(form);
            const savedNames = (submittedDay.existing?.images || []).map(photoName);
            const submission = await prepareCheckInSubmission(key, currentAccessToken, values, notePhotos, savedNames, draft.removedPhotoNames);
            if (accessToken !== currentAccessToken) return;
            // Undo can race a lost reply. A receipt proves the original was deleted,
            // and the old thumbnail cannot supply the file for a new upload.
            const missing = savedNames.filter(name => submission.confirmedRemovals.has(name) && !draft.removedPhotoNames.includes(name));
            if (missing.length) {
                const existing = participantState.eligibleDays.find(day => checkInDraftKey(day) === key)?.existing;
                if (existing) {
                    existing.images = existing.images.filter(image => !submission.confirmedRemovals.has(photoName(image)));
                    renderParticipant(participantState);
                }
                throw new Error(missing.length === 1
                    ? "The previous save removed a photo. Add it again to restore it."
                    : `The previous save removed ${missing.length} photos. Add them again to restore them.`);
            }
            const uploadPhotos = submission.photos.filter(photo => !submission.previouslySavedPhotos.has(photo));
            const payload: CheckInPayload = {
                accessToken: currentAccessToken,
                challengeDay: Number(form.dataset.day),
                sleep: draft.sleep,
                exercise: draft.exercise,
                nutrition: draft.nutrition,
                vices: draft.vices,
                note: note || null,
                submissionId: submission.id,
                removedPhotoNames: submission.removedPhotoNames
            };
            let result = await saveCheckInWithRecovery(payload, uploadPhotos, submission);
            // Whole snapshots can arrive after a newer timezone or discussion response.
            // Keep the final generation check and state acceptance in the same turn.
            while (accessToken === currentAccessToken && responseGeneration !== stateAcceptanceGeneration) {
                responseGeneration = stateAcceptanceGeneration;
                if (submission.receipt === "unchecked") submission.receipt = "unknown";
                result = await postJson(`${API}/participant`, { token: currentAccessToken });
            }
            if (accessToken !== currentAccessToken) return;
            const saved = result.eligibleDays.find(day => checkInDraftKey(day, result.participant.id) === key)?.existing;
            // A delayed reply or an idempotent retry can arrive after this day leaves the editable window.
            const closedDay = !result.eligibleDays.some(day => day.challengeDay === payload.challengeDay) &&
                result.public.days.some(day => day.challengeDay === payload.challengeDay && day.date === submittedDay.date);
            const history = closedDay ? result.public.leaderboard.find(row => row.participantId === currentParticipantId)
                ?.cells.find(cell => cell.challengeDay === payload.challengeDay && cell.checkedIn) : null;
            const historyNote = closedDay ? result.notes.find(note => note.participantId === currentParticipantId && note.challengeDay === payload.challengeDay) : null;
            const confirmed = saved || history;
            const confirmedNote = textareaText(saved?.note ?? historyNote?.note).trim();
            const confirmedImages = saved?.images || historyNote?.images || [];
            if (result.participant.id !== currentParticipantId || !confirmed ||
                QUESTIONS.some(question => confirmed[question.key] !== draft[question.key]) ||
                confirmedNote !== note || confirmedImages.length < submission.savedPhotoCount + uploadPhotos.length ||
                confirmedImages.some(image => payload.removedPhotoNames.includes(photoName(image)) || submission.confirmedRemovals.has(photoName(image)))) {
                throw invalidApiResponse(`${API}/check-in`);
            }
            clearPendingNotePhotos(key);
            checkInDrafts.delete(key);
            checkInResetUndo.delete(key);
            checkInSubmissions.delete(key);
            const stillOnSubmittedDay = selectedCheckInDay === payload.challengeDay;
            // Rendering can automatically switch to Home after the last due check-in.
            const stillViewingSubmittedDay = stillOnSubmittedDay && participantActiveTab === "checkin";
            if (adviceCheckInEditing?.participantId === result.participant.id && adviceCheckInEditing.challengeDay === payload.challengeDay) {
                if (result.pendingAdvicePrompt?.id !== adviceCheckInEditing.adviceId && adviceStoryDraft?.id === adviceCheckInEditing.adviceId) {
                    try { sessionStorage.removeItem(adviceStoryStorageKey(adviceStoryDraft.id)); } catch { /* The corrected check-in no longer needs this story. */ }
                    adviceStoryDraft = null;
                }
                adviceCheckInEditing = null;
                participantTabManual = false;
            }
            optimisticCheckIn = null;
            // An edit belongs in the currently displayed post even when other feed updates are queued.
            const ownPost = result.notes.find(note => note.participantId === currentParticipantId && note.challengeDay === payload.challengeDay);
            if (ownPost) result.updatedDiscussionThread = ownPost;
            acceptParticipantState(result);
            if (!confirmedNote && !confirmedImages.length &&
                !result.notes.some(note => note.participantId === result.participant.id && note.challengeDay === payload.challengeDay && note.advice)) {
                const postKey = discussionPermalink({ participantId: result.participant.id, challengeDay: payload.challengeDay, systemPostId: null });
                forgetDiscussionPost(postKey);
            }
            const nextMissing = getPendingCheckInDays(result)
                .sort((a, b) => a.challengeDay - b.challengeDay)[0];
            if (stillOnSubmittedDay) selectedCheckInDay = !submittedDay.existing && !result.pendingAdvicePrompt && nextMissing
                ? nextMissing.challengeDay : payload.challengeDay;
            renderAll();
            if (quoteBucket && stillViewingSubmittedDay && !result.pendingAdvicePrompt) void showRandomCheckInQuote(quoteBucket);
        } catch (err) {
            if (accessToken === currentAccessToken) {
                const attempt = checkInSubmissions.get(key);
                // A truncated or mismatched success body can hide a committed upload.
                // Check its receipt before retrying, including after editing the note.
                if (attempt?.receipt === "unchecked" && (err instanceof UnconfirmedCheckInError ||
                    (err instanceof ApiTransportError && err.httpStatus >= 200 && err.httpStatus < 300))) {
                    attempt.receipt = "unknown";
                }
                if (typeof attempt?.receipt === "object") checkInErrors.set(key, { label: "Saved", message: "Retry to refresh this day." });
                else if (attempt?.receipt === "unknown" || err instanceof UnconfirmedCheckInError || isTemporaryCheckInFailure(err)) {
                    checkInErrors.set(key, { label: "Save unconfirmed", message: err instanceof UnconfirmedCheckInError ? err.message : "Your draft is here. Retry to check." });
                } else checkInErrors.set(key, { label: "Not saved", message: messageOf(err) });
                rolledBack = true;
            }
        } finally {
            checkInSaving = null;
            const wasOptimistic = optimisticCheckIn !== null;
            optimisticCheckIn = null;
            document.querySelectorAll<HTMLFormElement>(".lmx-checkin-card").forEach(updateCheckInSaveState);
            if (wasOptimistic) {
                // Rollback: the day leaves the dashboard and board, and Retry nudges once.
                checkInMoments.delete(key);
                const current = document.querySelector<HTMLFormElement>(`.lmx-checkin-card[data-draft-key="${CSS.escape(key)}"]`);
                if (current && rolledBack) playCheckInMoment(current, "rollback");
                renderCheckInEcho();
            }
        }
    }

    class UnconfirmedCheckInError extends Error {
        constructor(message = "Your draft is here. Retry to check.") { super(message); }
    }

    function isTemporaryCheckInFailure(error: unknown): boolean {
        const status = error instanceof ApiTransportError ? error.httpStatus : hasProperties(error, "status") ? error.status : undefined;
        return typeof status === "number" && [0, 408, 500, 502, 503, 504].includes(status);
    }

    async function checkInReceipt(token: string, submissionId: string): Promise<CheckInReceipt> {
        try { return await postJson(`${API}/check-in/receipt`, { accessToken: token, submissionId, includePhotoNames: true }); }
        catch (error) {
            if (isTemporaryCheckInFailure(error)) throw error;
            throw new UnconfirmedCheckInError(messageOf(error));
        }
    }

    async function prepareCheckInSubmission(key: string, token: string, values: string, photos: File[], savedNames: string[], removedNames: string[]): Promise<CheckInSubmission> {
        const previous = checkInSubmissions.get(key);
        if (previous && photos.length) {
            // A picker creates a new File when the same picture is reattached. Compare
            // upload bytes only for replacements, never on first submit or while typing.
            const candidates = [...new Set([...previous.photos, ...previous.previouslySavedPhotos.keys()])]
                .filter(file => !photos.includes(file));
            if (candidates.length && photos.some(file => !previous.photos.includes(file))) {
                const hash = async (file: File) => discussionPhotoHash(await prepareNotePhotoFile(file));
                const hashes = await Promise.all(candidates.map(hash));
                photos = await Promise.all(photos.map(async file => {
                    if (previous.photos.includes(file) || previous.previouslySavedPhotos.has(file)) return file;
                    const digest = await hash(file);
                    const index = hashes.indexOf(digest);
                    if (index < 0) return file;
                    hashes.splice(index, 1);
                    return candidates.splice(index, 1)[0]!;
                }));
            }
        }
        if (previous && previous.values === values && previous.photos.length === photos.length && previous.photos.every((photo, i) => photo === photos[i])) return previous;

        const previouslySavedPhotos = new Map(previous?.previouslySavedPhotos);
        const confirmedRemovals = new Set(previous?.confirmedRemovals);
        if (previous && previous.receipt !== "unchecked") {
            const receipt = previous.receipt === "unknown" ? await checkInReceipt(token, previous.id) : previous.receipt;
            if (receipt.received) {
                // Match the receipt to the files sent in that request, never to positions in a later post.
                previous.removedPhotoNames.forEach(name => confirmedRemovals.add(name));
                for (const file of previouslySavedPhotos.keys()) {
                    if (!previous.photos.includes(file)) previouslySavedPhotos.delete(file);
                }
                const uploaded = previous.photos.filter(photo => !previouslySavedPhotos.has(photo));
                uploaded.forEach((photo, i) => previouslySavedPhotos.set(photo, receipt.photoNames[i]));
            }
        }
        const removals = new Set(removedNames.filter(name => !confirmedRemovals.has(name)));
        const retained = new Set(savedNames.filter(name => !removals.has(name) && !confirmedRemovals.has(name)));
        let unnamedPhotos = 0;
        for (const [file, name] of previouslySavedPhotos) {
            if (photos.includes(file)) {
                if (name) retained.add(name);
                else unnamedPhotos++; // Older receipts only confirm that the submission was saved.
            } else {
                if (!name) throw new UnconfirmedCheckInError("Refresh this day to remove the saved photo.");
                removals.add(name);
                retained.delete(name);
            }
        }
        const submission: CheckInSubmission = {
            id: window.crypto.randomUUID(), values, photos: [...photos], savedPhotoCount: retained.size + unnamedPhotos,
            previouslySavedPhotos, confirmedRemovals, removedPhotoNames: [...removals], receipt: "unchecked"
        };
        if (accessToken === token) checkInSubmissions.set(key, submission);
        return submission;
    }

    async function saveCheckInWithRecovery(payload: CheckInPayload, photos: File[], submission: CheckInSubmission): Promise<ParticipantState> {
        let recoveryDeadline = submission.receipt === "unchecked" ? undefined : Date.now() + CHECK_IN_RECOVERY_WINDOW_MS;
        for (const delay of CHECK_IN_RECOVERY_DELAYS_MS) {
            if (recoveryDeadline !== undefined && Date.now() + delay >= recoveryDeadline) break;
            if (delay) await new Promise(resolve => window.setTimeout(resolve, delay));
            if (accessToken !== payload.accessToken || (recoveryDeadline !== undefined && Date.now() >= recoveryDeadline)) break;
            try {
                if (recoveryDeadline !== undefined) {
                    // A dropped response can hide a committed upload. Only send the photos again after a receipt miss.
                    if (typeof submission.receipt !== "object") {
                        const receipt = await checkInReceipt(payload.accessToken, payload.submissionId);
                        if (receipt.received) submission.receipt = receipt;
                    }
                    if (accessToken !== payload.accessToken) break;
                    if (typeof submission.receipt === "object") return await postJson(`${API}/participant`, { token: payload.accessToken });
                }
                submission.receipt = "unchecked";
                return photos.length ? await postCheckInWithPhotos(payload, photos) : await postJson(`${API}/check-in`, payload);
            } catch (error) {
                if (!isTemporaryCheckInFailure(error)) throw error;
                if (submission.receipt === "unchecked") submission.receipt = "unknown";
                recoveryDeadline ??= Date.now() + CHECK_IN_RECOVERY_WINDOW_MS;
            }
        }
        throw new UnconfirmedCheckInError();
    }

    async function postCheckInWithPhotos(payload: CheckInPayload, photos: File[]): Promise<ParticipantState> {
        const formData = new FormData();
        formData.append("accessToken", payload.accessToken);
        formData.append("challengeDay", String(payload.challengeDay));
        formData.append("submissionId", payload.submissionId);
        formData.append("sleep", String(payload.sleep));
        formData.append("exercise", String(payload.exercise));
        formData.append("nutrition", String(payload.nutrition));
        formData.append("vices", String(payload.vices));
        if (payload.note) formData.append("note", payload.note);
        payload.removedPhotoNames.forEach(name => formData.append("removedPhotoNames", name));

        const prepared = await Promise.all(photos.map(prepareNotePhotoFile));
        prepared.forEach((photo, index) => {
            formData.append("notePhotos", photo, photo.name || `check-in-photo-${index + 1}.webp`);
        });

        return postForm(`${API}/check-in`, formData);
    }

    function collectCheckInDraft(form: HTMLFormElement): CheckInFormDraft {
        const readHabit = (key: HabitKey): number | null => {
            const input = form.querySelector<HTMLInputElement>(`.lmx-question[data-key="${key}"] .lmx-answer-input:checked`);
            return input ? clampHabitValue(Number(input.value)) : null;
        };
        const draft: CheckInFormDraft = {
            note: form.querySelector<HTMLTextAreaElement>("textarea")?.value || "",
            removedPhotoNames: removedPhotoNames(form),
            sleep: readHabit("sleep"),
            exercise: readHabit("exercise"),
            nutrition: readHabit("nutrition"),
            vices: readHabit("vices")
        };
        return draft;
    }

    function isCompleteCheckInDraft(draft: CheckInFormDraft): draft is CompleteCheckInFormDraft {
        return QUESTIONS.every(question => typeof draft[question.key] === "number");
    }

    // A Discussion edit or another tab can change the saved day before this draft
    // is reopened. Leave untouched fields to the latest snapshot, including on Undo.
    function checkInEdits(form: HTMLFormElement, draft: CheckInFormDraft): Partial<CheckInFormDraft> | null {
        const edits: Partial<CheckInFormDraft> = {};
        for (const { key } of QUESTIONS) {
            if (originalCheckInValue(form, key) !== draft[key]) edits[key] = draft[key];
        }
        if ((form.dataset.originalNote || "") !== draft.note.trim()) edits.note = draft.note;
        if (draft.removedPhotoNames.length) edits.removedPhotoNames = draft.removedPhotoNames;
        return Object.keys(edits).length || getPendingNotePhotos(form).length ? edits : null;
    }

    function originalCheckInValue(form: HTMLFormElement, key: HabitKey): number | null {
        const value = form.dataset[`original${capitalize(key)}`];
        return value === undefined || value === "" ? null : clampHabitValue(Number(value));
    }

    function resetCheckIn(form: HTMLFormElement): void {
        const key = checkInDayKey(form);
        if (checkInSaving?.key === key) return;
        const undo = checkInResetUndo.get(key);
        const edits = checkInEdits(form, collectCheckInDraft(form));
        const values: CheckInFormDraft = {
            sleep: originalCheckInValue(form, "sleep"), exercise: originalCheckInValue(form, "exercise"),
            nutrition: originalCheckInValue(form, "nutrition"), vices: originalCheckInValue(form, "vices"),
            note: form.dataset.originalNote || "", removedPhotoNames: []
        };
        if (edits) {
            checkInResetUndo.set(key, { edits, photos: [...getPendingNotePhotos(form)] });
            clearPendingNotePhotos(key);
        } else if (undo) {
            Object.assign(values, undo.edits);
            if (undo.photos.length) pendingNotePhotos.set(key, undo.photos);
            checkInResetUndo.delete(key);
        } else return;
        // Reset restores the last local snapshot. An interrupted edit may have
        // changed the saved day, so keep Retry available to check its receipt.
        const attempt = checkInSubmissions.get(key);
        if (form.dataset.saved !== "true" || !attempt || attempt.receipt === "unchecked") checkInErrors.delete(key);
        const feedback = form.querySelector<HTMLElement>("[data-photo-feedback]");
        if (feedback) feedback.textContent = "";
        const note = form.querySelector<HTMLTextAreaElement>("textarea");
        if (note) note.value = values.note;
        form.querySelectorAll<HTMLElement>("[data-saved-photo]").forEach(photo =>
            setPhotoRemoved(photo, values.removedPhotoNames.includes(photo.dataset.savedPhoto!)));
        const before = collectCheckInDraft(form);
        const changedHabits = QUESTIONS.map(question => question.key).filter(key => before[key] !== values[key]);
        rewindHabitAnswers(form, changedHabits);
        for (const key of changedHabits) {
            const control = form.querySelector<HTMLElement>(`.lmx-question[data-key='${key}']`);
            if (!control) continue;
            const value = values[key];
            control.querySelectorAll<HTMLInputElement>(".lmx-answer-input").forEach(input => { input.checked = Number(input.value) === value; });
            syncGrowthControl(control, value);
        }
        renderSelectedNotePhotoPreviews(form);
        updateCheckInSaveState(form);
    }

    function updateCheckInSaveState(form: HTMLFormElement): void {
        if (!form) return;
        const key = checkInDayKey(form);
        const draft = collectCheckInDraft(form);
        const button = form.querySelector<HTMLButtonElement>("button[type='submit']");
        const status = form.querySelector<HTMLElement>("[data-checkin-status]");
        const complete = isCompleteCheckInDraft(draft);
        const edits = checkInEdits(form, draft);
        const changed = edits !== null;
        const saved = !changed && form.dataset.saved === "true" && !checkInErrors.has(key);
        const savingThisDay = checkInSaving?.key === key;
        const note = form.querySelector<HTMLTextAreaElement>("textarea");
        const noteLength = draft.note.trim().length;
        const characterLimit = checkInCharacterLimit(form);
        if (note) {
            const editor = note.parentElement;
            if (!supportsContentFieldSizing && editor && editor.dataset.remarks !== draft.note) {
                editor.dataset.remarks = draft.note;
            }
            const over = Math.max(0, noteLength - characterLimit);
            note.dataset.characterLimit = String(characterLimit);
            note.setCustomValidity(over ? `Remove ${over} characters before saving.` : "");
            if (note.getAttribute("aria-invalid") !== String(over > 0)) note.setAttribute("aria-invalid", String(over > 0));
            const count = form.querySelector<HTMLElement>("[data-note-character-count]")!;
            updateControlText(count, over ? `${over} over` : `${noteLength}/${characterLimit}`);
            count.title = characterAllowanceDescription(characterLimit);
            count.setAttribute("aria-label", over ? `${over} characters over the limit` : `${noteLength} of ${characterLimit} characters`);
            count.classList.toggle("over-limit", over > 0);
        }
        if (changed) {
            checkInDrafts.set(key, edits);
            checkInResetUndo.delete(key);
        } else checkInDrafts.delete(key);
        form.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLButtonElement>(".lmx-checkin-entry input, .lmx-checkin-entry textarea, .lmx-checkin-entry button").forEach(control => {
            control.disabled = savingThisDay || control.matches(".is-local-photo[aria-busy=true]");
        });
        updatePhotoPickerControls(form, savingThisDay);
        if (button) {
            button.disabled = !!checkInSaving || !complete || (!changed && !checkInErrors.has(key)) || noteLength > characterLimit;
            updateButtonBusy(button, savingThisDay);
            // Optimistic: while the submitted answers are in flight the button already reads Saved;
            // aria-busy stays on and the progress announcement waits for the server.
            if (savingThisDay || saved) {
                if (button.textContent !== "Saved") button.innerHTML = `<i class="fas fa-check" aria-hidden="true"></i>Saved`;
            } else updateControlText(button, checkInErrors.has(key) ? "Retry" : "Save");
            if (savingThisDay) button.setAttribute("aria-label", "Saving…");
            else button.removeAttribute("aria-label");
        }
        form.dataset.lmxComplete = String(complete);
        form.toggleAttribute("data-lmx-optimistic", savingThisDay);
        const reset = form.querySelector<HTMLButtonElement>("[data-checkin-reset]");
        if (reset) {
            const canUndo = !changed && checkInResetUndo.has(key);
            reset.hidden = !changed && !canUndo;
            reset.title = canUndo ? "Undo reset" : "Reset this check-in";
            reset.setAttribute("aria-label", reset.title);
            if (canUndo) updateControlText(reset, "Undo");
            else if (!reset.querySelector(".fa-rotate-left")) reset.innerHTML = `<i class="fas fa-rotate-left" aria-hidden="true"></i>`;
        }
        const progress = form.querySelector<HTMLElement>("[data-checkin-progress]");
        if (progress) {
            const answered = QUESTIONS.filter(q => draft[q.key] !== null).length;
            updateControlText(progress, checkInSaving
                ? savingThisDay ? "" : `Saving Day ${checkInSaving.day}…`
                : saved ? "Saved"
                    : complete ? "" : `${answered}/${QUESTIONS.length} answered`);
            progress.classList.toggle("visually-hidden", saved && !checkInSaving);
        }
        if (status) {
            const error = checkInErrors.get(key);
            updateControlText(status, error ? `${error.label}. ${error.message}` : "");
            status.classList.toggle("error", !!error && error.label !== "Saved");
            status.classList.toggle("success", error?.label === "Saved");
        }
        document.querySelectorAll<HTMLButtonElement>(".lmx-checkin-switcher button").forEach(day => {
            const label = day.querySelector("em");
            const dirty = checkInDrafts.has(day.dataset.draftKey || "");
            day.classList.toggle("has-draft", dirty);
            if (label) {
                const error = checkInErrors.get(day.dataset.draftKey || "");
                updateControlText(label, checkInSaving?.key === day.dataset.draftKey ? "Saving…" : error?.label ?? (dirty ? "In progress" : day.dataset.saved === "true" ? "Saved" : "Due"));
                label.classList.toggle("visually-hidden", day.getAttribute("aria-pressed") === "true");
            }
        });
    }

    function hasProfileTimeZoneChanges(): boolean {
        return !!profileTimeZoneDraft && profileTimeZoneDraft.participantId === participantState?.participant.id
            && (profileTimeZoneDraft.unconfirmed
                || profileTimeZoneDraft.timeZoneId !== preferredTimeZoneId(participantState.participant.timeZoneId || "UTC"));
    }

    function renderProfileTimeZoneControls(): void {
        const draft = profileTimeZoneDraft;
        if (!draft || draft.participantId !== participantState?.participant.id) return;
        setSelectValue(requiredSelect("lmxEditTimeZone"), draft.timeZoneId);
        const button = requiredButton("lmxSaveProfileButton");
        const changed = hasProfileTimeZoneChanges();
        // Keep focus on the action as its request completes; guard submission below.
        button.setAttribute("aria-disabled", String(draft.saving || !changed));
        updateButtonBusy(button, draft.saving);
        updateControlText(button, draft.saving ? "Saving…" : draft.error && changed ? "Retry" : "Save");
        setStatus("lmxEditStatus", changed ? draft.error : "", changed && !!draft.error);
        renderTimeZoneSuggestion();
    }

    function getTimeZoneSuggestion() {
        if (!participantState || !profileTimeZoneDraft || profileTimeZoneDraft.saving || hasProfileTimeZoneChanges()
            || isParticipantTabLocked("profile", participantState)) return null;
        try {
            // Compare timezone identities, not UTC offsets: DST is not travel,
            // and IANA aliases such as Calcutta/Kolkata describe the same zone.
            const deviceZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
            const savedZone = participantState.participant.timeZoneId;
            const deviceIdentity = deviceZone && resolveTimeZoneId(deviceZone);
            const savedIdentity = savedZone && resolveTimeZoneId(savedZone);
            if (!deviceIdentity || !savedIdentity || deviceIdentity === savedIdentity) return null;
            const storageKey = `lmxTimeZoneChoice:${participantState.participant.id}`;
            const choice = JSON.stringify([savedIdentity, deviceIdentity]);
            const key = `${storageKey}:${choice}`;
            if (handledTimeZoneSuggestions.has(key) || safeStorageGet(storageKey) === choice) return null;
            return { deviceZone: preferredTimeZoneId(deviceZone), savedZone, storageKey, choice, key };
        } catch (_) {
            // An unavailable device timezone is not evidence of a change.
            return null;
        }
    }

    function renderTimeZoneSuggestion(): void {
        const panel = document.getElementById("lmxTimeZoneSuggestion");
        if (!panel) return;
        const suggestion = getTimeZoneSuggestion();
        const returnFocus = !suggestion && panel.contains(document.activeElement);
        panel.hidden = !suggestion;
        panel.dataset.suggestionKey = suggestion?.key || "";
        if (returnFocus) document.querySelector<HTMLElement>("[data-lmx-tab][aria-selected='true']")?.focus({ preventScroll: true });
        if (!suggestion) return;
        const message = `Your device uses ${timeZoneDisplayName(suggestion.deviceZone)}. Your challenge uses ${timeZoneDisplayName(suggestion.savedZone)}.`;
        const description = document.getElementById("lmxTimeZoneSuggestionDescription");
        if (description && description.textContent !== message) description.textContent = message;
        const keep = requiredButton("lmxKeepTimeZoneButton");
        const label = `Keep ${timeZoneDisplayName(suggestion.savedZone).split(", ")[0]}`;
        if (keep.textContent !== label) keep.textContent = label;
    }

    function handleTimeZoneSuggestion(review: boolean): void {
        const suggestion = getTimeZoneSuggestion();
        // Recheck on click in case the device or saved zone changed since render.
        if (!suggestion || document.getElementById("lmxTimeZoneSuggestion")?.dataset.suggestionKey !== suggestion.key) {
            renderTimeZoneSuggestion();
            return;
        }
        handledTimeZoneSuggestions.add(suggestion.key);
        if (review && profileTimeZoneDraft) {
            profileTimeZoneDraft.timeZoneId = suggestion.deviceZone;
            profileTimeZoneDraft.error = "";
            setParticipantTab("profile", true);
            renderProfileTimeZoneControls();
            requiredButton("lmxEditTimeZoneButton").focus();
        } else {
            safeStorageSet(suggestion.storageKey, suggestion.choice);
            renderTimeZoneSuggestion();
        }
    }

    async function saveProfileTimeZone(): Promise<void> {
        const draft = profileTimeZoneDraft;
        if (!accessToken || !participantState || !draft || draft.saving || !hasProfileTimeZoneChanges()) return;
        const currentAccessToken = accessToken;
        let responseState = participantState;
        const submittedTimeZone = draft.timeZoneId;
        const pictureBeforeSave = participantState.participant.profileImageUrl;
        draft.saving = true;
        draft.error = "";
        renderProfileTimeZoneControls();
        try {
            let result = await postJson(`${API}/edit`, { accessToken: currentAccessToken, timeZoneId: submittedTimeZone });
            // Reject the response before a concurrent refresh can supersede it.
            if (result.participant.id !== draft.participantId ||
                preferredTimeZoneId(result.participant.timeZoneId) !== preferredTimeZoneId(submittedTimeZone)) {
                throw invalidApiResponse(`${API}/edit`);
            }
            // A check-in may have completed while this older profile snapshot was in flight.
            // Picture-only updates are merged below without replacing the whole state.
            while (accessToken === currentAccessToken && responseState !== participantState) {
                responseState = participantState;
                result = await postJson(`${API}/participant`, { token: currentAccessToken });
                if (result.participant.id !== draft.participantId) throw invalidApiResponse(`${API}/participant`);
            }
            if (profileTimeZoneDraft !== draft || accessToken !== currentAccessToken || participantState?.participant.id !== draft.participantId) return;
            if (participantState.participant.profileImageUrl !== pictureBeforeSave) {
                // A photo completed after this timezone request began.
                setProfilePictureInState(result, participantState.participant.profileImageUrl);
            }
            // Accept the response's eligibility/call state, while retaining an edit
            // made after this request began (including a return to the old timezone).
            if (draft.timeZoneId === submittedTimeZone) draft.timeZoneId = preferredTimeZoneId(result.participant.timeZoneId || "UTC");
            draft.unconfirmed = false;
            acceptParticipantState(result);
            renderAll();
        } catch (err) {
            if (profileTimeZoneDraft === draft && accessToken === currentAccessToken) {
                // The server may have committed even when its response was lost.
                // Keep a reverted selection retryable until a save is confirmed.
                draft.unconfirmed = true;
                draft.error = hasProperties(err, "status") ? messageOf(err) : "Couldn’t confirm the timezone. Try again.";
            }
        } finally {
            if (profileTimeZoneDraft === draft) {
                draft.saving = false;
                renderProfileTimeZoneControls();
            }
        }
    }

    async function uploadProfilePicture(file: File, input: HTMLInputElement): Promise<void> {
        if (!accessToken || !participantState || profilePictureDraft?.uploading || participantState.participant.athleteSlug || participantState.participant.athleteUrl) return;
        const currentAccessToken = accessToken;
        if (!profilePictureDraft || profilePictureDraft.file !== file) {
            clearProfilePictureDraft();
            profilePictureDraft = { participantId: participantState.participant.id, file, preparedFile: null, previewUrl: null, uploading: false, error: "" };
        }
        const draft = profilePictureDraft;
        draft.uploading = true;
        draft.error = "";
        input.value = "";
        renderProfilePictureControls(participantState.participant);
        let restoreUploadFocus = false;
        try {
            if (!draft.preparedFile) {
                draft.preparedFile = await prepareChallengePhoto(file, "profile");
                if (profilePictureDraft !== draft) return;
                try { draft.previewUrl = URL.createObjectURL(draft.preparedFile); } catch { /* The file can still upload without a local preview. */ }
                renderProfilePictureControls(participantState.participant);
            }
            const formData = new FormData();
            formData.append("accessToken", currentAccessToken);
            formData.append("profilePicture", draft.preparedFile, draft.preparedFile.name || "profile-picture.jpg");

            const result = await postForm(`${API}/profile-picture`, formData);
            if (profilePictureDraft !== draft || accessToken !== currentAccessToken || participantState.participant.id !== draft.participantId) return;
            if (result.participant.id !== draft.participantId || !result.participant.profileImageUrl?.trim()) {
                throw invalidApiResponse(`${API}/profile-picture`);
            }
            // This response owns only the picture. A concurrent timezone save or
            // another view may already have newer state and unfinished edits.
            const image = result.participant.profileImageUrl;
            setProfilePictureInState(participantState, image);
            const publicRow = publicState?.leaderboard.find(row => row.participantId === draft.participantId);
            if (publicRow) publicRow.profileImageUrl = image;
            stateAcceptanceGeneration++;
            hydrateRenderedParticipantAvatars();
            restoreUploadFocus = document.activeElement?.id === "lmxChooseProfilePictureButton";
            clearProfilePictureDraft();
        } catch (err) {
            if (profilePictureDraft === draft && accessToken === currentAccessToken) {
                draft.error = err instanceof PhotoPreparationError || hasProperties(err, "status") ? messageOf(err) : "Couldn’t upload the picture. Try again.";
            }
        } finally {
            if (profilePictureDraft === draft) draft.uploading = false;
            input.disabled = !!profilePictureDraft?.uploading;
            if (participantState) renderProfilePictureControls(participantState.participant);
            if (restoreUploadFocus) requiredButton("lmxProfilePictureButton").focus({ preventScroll: true });
        }
    }

    function clearProfilePictureDraft(): void {
        if (profilePictureDraft?.previewUrl) URL.revokeObjectURL(profilePictureDraft.previewUrl);
        profilePictureDraft = null;
    }

    function setProfilePictureInState(state: ParticipantState, image: string | null): void {
        state.participant.profileImageUrl = image;
        const row = state.public.leaderboard.find(row => row.participantId === state.participant.id);
        if (row) row.profileImageUrl = image;
    }

    class PhotoPreparationError extends Error { }

    function prepareNotePhotoFile(file: File): Promise<File> {
        let prepared = preparedDiscussionPhotos.get(file);
        if (!prepared) {
            prepared = prepareChallengePhoto(file, "discussion").catch(error => {
                preparedDiscussionPhotos.delete(file);
                throw error;
            });
            preparedDiscussionPhotos.set(file, prepared);
        }
        return prepared;
    }

    async function prepareChallengePhoto(file: File, purpose: "profile" | "discussion"): Promise<File> {
        const heic = LwcUploadPhoto.isHeic(file);
        if (heic && file.size > 32 * 1024 * 1024) throw new PhotoPreparationError("Choose a photo under 32 MB.");
        const profile = purpose === "profile";
        if (profile && !heic && file.size <= 1024 * 1024 && /^image\/(jpeg|png|webp)$/i.test(file.type)) return file;

        try {
            if (heic) return await LwcUploadPhoto.withHeicImage(file, image => encodeChallengePhoto(file, image, profile));
            const image = await loadProfileBitmap(file);
            try { return await encodeChallengePhoto(file, image, profile); }
            finally { closeImageBitmap(image); }
        } catch {
            if (heic) throw new PhotoPreparationError(LwcUploadPhoto.recovery);
            return file;
        }
    }

    async function encodeChallengePhoto(file: File, image: HTMLImageElement | ImageBitmap, profile: boolean): Promise<File> {
        const canvas = document.createElement("canvas");
        try {
            const maxDimension = profile ? 1600 : NOTE_PHOTO_MAX_DIMENSION;
            const scale = Math.min(1, maxDimension / Math.max(image.width, image.height));
            canvas.width = Math.max(1, Math.round(image.width * scale));
            canvas.height = Math.max(1, Math.round(image.height * scale));
            const ctx = canvas.getContext("2d")!;
            ctx.fillStyle = "#ffffff";
            ctx.fillRect(0, 0, canvas.width, canvas.height);
            ctx.drawImage(image, 0, 0, canvas.width, canvas.height);

            let blob = profile ? null : await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, "image/webp", 0.86));
            if (blob?.type !== "image/webp") {
                blob = await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, "image/jpeg", 0.88));
            }
            if (!blob) throw new Error("Photo encoding failed.");
            const extension = blob.type === "image/webp" ? "webp" : "jpg";
            return new File([blob], replaceImageExtension(file.name, extension), { type: blob.type });
        } finally {
            canvas.width = canvas.height = 0;
        }
    }

    async function loadProfileBitmap(file: File): Promise<ImageBitmap | HTMLImageElement> {
        if (typeof globalThis.createImageBitmap === "function") {
            try {
                return await createImageBitmap(file, { imageOrientation: "from-image" });
            } catch (_) {
            }
        }

        return await new Promise<HTMLImageElement>((resolve, reject) => {
            const url = URL.createObjectURL(file);
            const image = new Image();
            image.onload = () => {
                URL.revokeObjectURL(url);
                resolve(image);
            };
            image.onerror = () => {
                URL.revokeObjectURL(url);
                reject(new Error("Image preview failed"));
            };
            image.src = url;
        });
    }

    function closeImageBitmap(bitmap: ImageBitmap | HTMLImageElement): void {
        if ("close" in bitmap && typeof bitmap.close === "function") bitmap.close();
    }

    function replaceImageExtension(name: string, extension: string): string {
        const clean = String(name || "profile-picture").replace(/\.[^.]+$/, "");
        return `${clean || "profile-picture"}.${extension}`;
    }

    function forgetDiscussionPost(postKey: string): void {
        discussionFeedNotes.delete(postKey);
        discussionFeedUpdates.delete(postKey);
        discussionFeedPending.delete(postKey);
        discussionFeedOrder = discussionFeedOrder.filter(value => value !== postKey);
        if (linkedDiscussionThread && discussionPermalink(linkedDiscussionThread) === postKey) linkedDiscussionThread = null;
    }

    function renderNotes(notes: ParticipantNote[], participantView: boolean): void {
        const container = document.getElementById("lmxNotes");
        if (!container) return;
        if (linkedDiscussionThread) linkedDiscussionThread = notes.find(note =>
            discussionPermalink(note) === discussionPermalink(linkedDiscussionThread!)) || linkedDiscussionThread;
        const restoreDraftFocus = preserveDiscussionDraftFocus(container);
        const editingFocus = document.activeElement instanceof HTMLElement && document.activeElement.closest(".lmx-post-editor, .lmx-advice-story-editor")
            ? document.activeElement : null;
        const anchor = discussionFeedAnchor();
        syncDiscussionFeed(notes);
        if (!discussionFeedOrder.length) {
            container.innerHTML = `<div class="lmx-note lmx-note-empty"><strong>No discussion yet.</strong></div>`;
            updateDiscussionFeedControls();
            return;
        }

        const canReply = participantView && !!participantState;
        const existing = new Map(Array.from(container.querySelectorAll<HTMLElement>("article[data-feed-key]"))
            .map(article => [article.dataset.feedKey!, article]));
        container.querySelector(":scope > div")?.remove();
        let previous: HTMLElement | null = null;
        const visibleKeys = discussionFeedOrder.slice(0, discussionFeedVisible);
        if (searchThread && !visibleKeys.includes(searchThread)) visibleKeys.push(searchThread);
        for (const key of visibleKeys) {
            const note = discussionFeedNotes.get(key);
            if (!note) continue;
            let article = existing.get(key);
            existing.delete(key);
            const signature = JSON.stringify([note, canReply, discussionFeedOwner, discussionCharacterLimit(), unavailableDiscussionThreads.has(key)]);
            if (!article || renderedDiscussionNotes.get(article) !== signature) {
                const images = Array.isArray(note.images) ? note.images : [];
                const imageHtml = images.length
                    ? `<div class="lmx-note-photo-grid" data-photos="${images.length}">${images.map((image, index) => notePhotoHtml(image, `${note.participantId}-${note.challengeDay}-${index}`)).join("")}</div>`
                    : "";
                const template = document.createElement("template");
                template.innerHTML = `<article class="lmx-note${note.kind === "announcement" ? " lmx-announcement" : ""}${note.kind === "participant-joined" ? " lmx-joined" : ""}${note.advice ? " lmx-advice-post" : ""}${discussionNeedsAdvice(note) ? " lmx-needs-advice" : ""}" tabindex="-1" data-feed-key="${escAttr(key)}"
                data-discussion-post-participant-id="${escAttr(note.participantId)}"
                data-discussion-post-challenge-day="${escAttr(note.challengeDay)}"
                data-discussion-system-post-id="${escAttr(note.systemPostId || "")}">
                ${discussionPostHeaderHtml(note, canReply)}
                ${discussionOpeningPostHtml(note)}
                ${imageHtml}
                ${note.advice ? '<div class="lmx-advice-entry-slot"></div>' : ""}
                ${discussionRepliesHtml(note)}
                ${discussionQuickReplyHtml(note, canReply)}
                <div class="lmx-discussion-reply-slot"></div>
            </article>`;
                const replacement = template.content.firstElementChild as HTMLElement;
                const composers = Array.from(article?.querySelectorAll<HTMLElement>("[data-discussion-draft]") || []);
                article?.replaceWith(replacement);
                for (const composer of composers) {
                    const draft = discussionDrafts.get(composer.dataset.discussionDraft || "");
                    const slot = draft ? discussionDraftSlot(replacement, draft) : null;
                    if (!slot) continue;
                    revealDiscussionDraftSlot(slot);
                    slot.hidden = false;
                    slot.append(composer);
                    if (draft?.editReplyId) slot.closest("[data-discussion-reply-id]")
                        ?.querySelector<HTMLElement>("[data-discussion-reply-body]")?.setAttribute("hidden", "");
                }
                article = replacement;
                renderedDiscussionNotes.set(article, signature);
            }
            article.classList.toggle("lmx-match", key === searchThread);
            if (article.previousElementSibling !== previous || article.parentElement !== container) {
                if (previous) previous.after(article);
                else container.prepend(article);
            }
            const editor = canReply && note.participantId === participantState?.participant.id && discussionPostEditors.get(key);
            if (editor && editor.parentElement !== article) {
                article.querySelector(".lmx-discussion-post-header")!.after(editor);
                article.querySelector("[data-edit-post]")?.setAttribute("aria-expanded", "true");
            }
            const storyEditor = canReply && note.participantId === participantState?.participant.id && adviceStoryEditors.get(key);
            if (storyEditor) {
                const story = article.querySelector(".lmx-advice-story");
                if (story && storyEditor.form.parentElement !== story) story.append(storyEditor.form);
                storyEditor.refresh();
            }
            previous = article;
        }
        if (editingFocus?.isConnected && document.activeElement === document.body) editingFocus.focus({ preventScroll: true });
        existing.forEach(article => article.remove());
        wireDiscussionControls(container);
        updateDiscussionFeedControls();
        restoreDiscussionFeedAnchor(anchor);
        restoreDraftFocus();
        if (discussionFeedRestoredAnchor && !isDiscussionHash()) {
            const bookmark = discussionFeedRestoredAnchor;
            discussionFeedRestoredAnchor = null;
            requestAnimationFrame(() => restoreDiscussionFeedAnchor(bookmark));
        }
    }

    function editDiscussionPost(article: HTMLElement, note: ParticipantNote): void {
        const key = discussionPermalink(note);
        const open = discussionPostEditors.get(key);
        if (open) { open.querySelector("textarea")?.focus(); return; }

        const original = textareaText(note.note);
        const limit = discussionCharacterLimit(original);
        const id = `lmx-post-edit-${note.challengeDay}`;
        const form = document.createElement("form");
        form.className = "lmx-post-editor lmx-discussion-reply-composer";
        form.dataset.draftKey = `post:${key}`;
        const photoUploads: EditPhotoUpload[] = [];
        form.innerHTML = `<div class="lmx-mention-field"><label for="${id}">Remarks</label>
            <textarea id="${id}" rows="3" role="combobox" aria-autocomplete="list" aria-haspopup="listbox"
                aria-expanded="false" aria-controls="${id}-mentions" aria-describedby="${id}-count"></textarea>
            <div id="${id}-mentions" class="lmx-mention-options" role="listbox" aria-label="Mention a participant" hidden></div></div>
            ${editableSavedPhotosHtml(note.images || [], id)}
            <div class="lmx-note-photo-grid pending" data-photo-previews></div>
            <div class="lmx-photo-feedback" data-photo-feedback role="status"></div>
            <div class="lmx-discussion-reply-actions">
                <span class="lmx-discussion-composer-meta" id="${id}-count"></span>
                ${notePhotoPickerHtml(id, (note.images || []).length >= MAX_NOTE_PHOTOS)}
                <button type="button" class="lmx-discussion-quiet-action" data-cancel>Cancel</button>
                <button type="submit" class="lmx-button" aria-keyshortcuts="Control+Enter Meta+Enter">Save</button>
            </div><div class="lmx-status" role="status"></div>`;
        const input = form.querySelector("textarea")!;
        const submit = form.querySelector<HTMLButtonElement>("[type=submit]")!;
        const cancel = form.querySelector<HTMLButtonElement>("[data-cancel]")!;
        const status = form.querySelector<HTMLElement>(".lmx-status")!;
        const count = form.querySelector<HTMLElement>(".lmx-discussion-composer-meta")!;
        const trigger = () => document.querySelector<HTMLButtonElement>(`article[data-feed-key="${CSS.escape(key)}"] [data-edit-post]`);
        const close = () => {
            discussionPostEditors.delete(key);
            clearPendingNotePhotos(checkInDayKey(form));
            form.remove();
            trigger()?.setAttribute("aria-expanded", "false");
        };
        const update = () => {
            const pending = getPendingNotePhotos(form);
            const body = input.value.trim();
            const changed = body !== original || removedPhotoNames(form).length > 0 || pending.length > 0;
            const emptyThread = !body && !pending.length && !note.advice && effectiveDiscussionReplyCount(note) > 0 &&
                !form.querySelector("[data-saved-photo]:not([data-removed])");
            count.textContent = `${body.length}/${limit}`;
            const over = body.length > limit;
            input.setAttribute("aria-invalid", String(over));
            const unavailable = unavailableDiscussionThreads.has(key);
            status.textContent = unavailable ? "This discussion is no longer available. Your draft is kept."
                : emptyThread ? "Keep a remark or photo for the replies in this thread." : "";
            submit.disabled = !changed || over || emptyThread || unavailable;
            updatePhotoPickerControls(form, form.hasAttribute("aria-busy") || unavailable);
            form.toggleAttribute("data-dirty", changed);
        };
        input.value = original;
        article.querySelector(".lmx-discussion-post-header")!.after(form);
        trigger()?.setAttribute("aria-expanded", "true");
        discussionPostEditors.set(key, form);
        wireMentionAutocomplete(input, update);
        wireNotePhotoPicker(form, update, () => !form.hasAttribute("aria-busy") && !unavailableDiscussionThreads.has(key));
        cancel.addEventListener("click", () => {
            close();
            if (unavailableDiscussionThreads.has(key)) {
                forgetDiscussionPost(key);
                renderParticipantDiscussion(participantState!);
                document.querySelector<HTMLElement>("#lmxNotes article")?.focus({ preventScroll: true });
            } else trigger()?.focus({ preventScroll: true });
        });
        wireInlineEditKeys(form, cancel, submit);
        form.addEventListener("submit", async event => {
            event.preventDefault();
            if (!accessToken || submit.disabled) return;
            const token = accessToken;
            const generation = stateAcceptanceGeneration;
            const body = input.value.trim();
            const removed = removedPhotoNames(form);
            const controls = form.querySelectorAll<HTMLButtonElement | HTMLTextAreaElement | HTMLInputElement>(":is(button, textarea, input):enabled");
            controls.forEach(control => { control.disabled = true; });
            form.setAttribute("aria-busy", "true");
            status.textContent = "Saving…";
            try {
                const payload = { accessToken: token, challengeDay: note.challengeDay, originalNote: original, note: body, removedPhotoNames: removed };
                const files = getPendingNotePhotos(form);
                let result = files.length
                    ? await postForm(`${API}/discussion/post/edit`, await discussionEditFormData(payload, files, photoUploads))
                    : await postJson(`${API}/discussion/post/edit`, payload);
                const updated = result.updatedDiscussionThread;
                const retained = note.images.filter(image => !removed.includes(photoName(image)));
                if (result.participant.id !== note.participantId ||
                    (updated && (updated.participantId !== note.participantId || updated.challengeDay !== note.challengeDay)) ||
                    (updated ? !confirmsDiscussionCaption(original, body, updated.note) : !!body) ||
                    !confirmsDiscussionPhotos(updated?.images, retained.length + files.length, removed)) {
                    throw new Error("Couldn’t confirm the changes. Your draft is kept.");
                }
                result = await reconcileDiscussionEdit(result, note, token, generation);
                if (token !== accessToken || result.participant.id !== note.participantId) return;
                const restoreFocus = form.contains(document.activeElement) || document.activeElement === document.body;
                close();
                acceptParticipantState(result);
                if (!result.updatedDiscussionThread) forgetDiscussionPost(key);
                renderAll();
                if (restoreFocus) {
                    const target = trigger() || document.querySelector<HTMLElement>("#lmxNotes article") || document.getElementById("lmxNotesTitle");
                    if (target && !target.hasAttribute("tabindex") && !target.matches("button")) target.tabIndex = -1;
                    target?.focus({ preventScroll: true });
                }
            } catch (error) {
                if (hasProperties(error, "status") && error.status === 409 && token === accessToken) {
                    try {
                        const latest = (await lookupDiscussionThread(note)).note;
                        if (latest && token === accessToken) {
                            discussionFeedNotes.set(key, latest);
                            discussionFeedUpdates.delete(key);
                            renderNotes(currentDiscussionNotes(), true);
                        }
                    } catch { /* Keep the draft and the server's conflict message if the refresh fails. */ }
                }
                if (token !== accessToken) return;
                controls.forEach(control => { control.disabled = false; });
                form.removeAttribute("aria-busy");
                update();
                status.textContent = messageOf(error);
            }
        });
        input.focus();
    }

    async function discussionEditFormData(payload: DiscussionPostEditPayload | DiscussionReplyEditPayload, files: File[], uploads: EditPhotoUpload[]): Promise<FormData> {
        const data = new FormData();
        const { removedPhotoNames, ...fields } = payload;
        for (const [name, value] of Object.entries(fields)) data.append(name, String(value));
        removedPhotoNames?.forEach(name => data.append("removedPhotoNames", name));
        const prepared = await Promise.all(files.map(prepareNotePhotoFile));
        const hashes = await Promise.all(prepared.map(discussionPhotoHash));
        if (payload.accessToken !== accessToken) throw new Error("Your session has changed.");
        // Match the encoded files even when a reply draft is reopened and its photos reattached.
        const previous = uploads.splice(0);
        prepared.forEach((photo, index) => {
            const hash = hashes[index]!;
            const match = previous.findIndex(upload => upload.hash === hash);
            const upload = match < 0 ? { hash, id: crypto.randomUUID() } : previous.splice(match, 1)[0]!;
            uploads.push(upload);
            data.append("photoIds", upload.id);
            data.append("photos", photo, photo.name);
        });
        return data;
    }

    function confirmsDiscussionCaption(original: string, submitted: string, saved: string | null): boolean {
        // For a photo-only edit the server keeps any newer caption from another tab.
        return submitted === original || textareaText(saved) === submitted;
    }

    function confirmsDiscussionPhotos(images: CheckInImage[] = [], minimum: number, removed: string[] = []): boolean {
        return images.length >= minimum && !images.some(image => removed.includes(photoName(image)));
    }

    async function reconcileDiscussionEdit(result: ParticipantState, note: ParticipantNote, token: string, generation: number): Promise<ParticipantState> {
        while (token === accessToken && generation !== stateAcceptanceGeneration) {
            generation = stateAcceptanceGeneration;
            result = await postJson(`${API}/participant`, { token });
            const latest = result.notes.find(post => post.participantId === note.participantId && post.challengeDay === note.challengeDay);
            if (latest) result.updatedDiscussionThread = latest;
            else {
                try { result.updatedDiscussionThread = (await lookupDiscussionThread(note)).note; }
                catch (error) {
                    if (!hasProperties(error, "status") || error.status !== 404) throw error;
                    result.updatedDiscussionThread = null;
                }
            }
        }
        return result;
    }

    function wireInlineEditKeys(form: HTMLFormElement, cancel: HTMLButtonElement, save: HTMLButtonElement): void {
        form.addEventListener("keydown", event => {
            if (event.isComposing || event.defaultPrevented) return;
            if (event.key === "Escape" && !cancel.disabled) {
                event.preventDefault();
                event.stopPropagation();
                cancel.click();
            } else if (event.key === "Enter" && (event.ctrlKey || event.metaKey) && event.target instanceof HTMLTextAreaElement) {
                event.preventDefault();
                if (!save.disabled) save.click();
            }
        });
    }

    function editAdviceStory(story: HTMLElement, note: ParticipantNote, advice: AdviceThread): void {
        const key = discussionPermalink(note);
        if (adviceStoryEditors.has(key)) return;
        const id = `lmxAdviceEdit-${escAttr(advice.id)}`;
        const form = document.createElement("form");
        form.className = "lmx-advice-story-editor";
        form.innerHTML = `<label for="${id}">Edit your story</label>
            <textarea id="${id}" rows="4" aria-describedby="${id}-count"></textarea>
            <div class="lmx-discussion-reply-actions"><span id="${id}-count" class="lmx-advice-story-count"></span>
            <button class="lmx-discussion-quiet-action" type="button">Cancel</button>
            <button class="lmx-button" type="submit" aria-keyshortcuts="Control+Enter Meta+Enter">Save story</button></div>
            <p class="lmx-status" role="status"></p>`;
        const textarea = form.querySelector("textarea")!;
        const count = form.querySelector<HTMLElement>(".lmx-advice-story-count")!;
        const status = form.querySelector<HTMLElement>(".lmx-status")!;
        const save = form.querySelector<HTMLButtonElement>("[type=submit]")!;
        const cancel = form.querySelector<HTMLButtonElement>("[type=button]")!;
        let original = advice.story;
        let errorMessage = "";
        textarea.value = original;

        function refresh(): void {
            const latest = discussionFeedNotes.get(key)?.advice;
            const busy = save.hasAttribute("aria-busy");
            if (!busy && latest && latest.story !== original && (textarea.value.trim() === original || textarea.value.trim() === latest.story)) {
                original = latest.story;
                textarea.value = original;
            }
            const changed = textarea.value.trim() !== original;
            const over = updateAdviceStoryCount(textarea, count, latest?.storyCharacterLimit ?? advice.storyCharacterLimit);
            const blocked = !latest || unavailableDiscussionThreads.has(key) ? "This discussion is no longer available. Your draft is kept."
                : latest.withdrawn ? "This request was withdrawn. You can copy your draft before canceling."
                : !busy && latest.story !== original ? "This story changed. Copy your draft or cancel to see the latest version." : "";
            form.toggleAttribute("data-dirty", changed);
            save.disabled = busy || !changed || over || !textarea.value.trim() || !!blocked;
            status.textContent = blocked || errorMessage;
        }
        function close(): void {
            adviceStoryEditors.delete(key);
            form.remove();
        }
        const focusTrigger = () => document.querySelector<HTMLButtonElement>(`article[data-feed-key="${CSS.escape(key)}"] [data-advice-edit]`)?.focus({ preventScroll: true });
        cancel.addEventListener("click", () => { close(); focusTrigger(); });
        textarea.addEventListener("input", () => { errorMessage = ""; refresh(); });
        wireInlineEditKeys(form, cancel, save);
        form.addEventListener("submit", async event => {
            event.preventDefault();
            const token = accessToken;
            const latest = discussionFeedNotes.get(key)?.advice;
            if (save.disabled || !token || !latest) return;
            const submitted = textarea.value.trim();
            const generation = stateAcceptanceGeneration;
            const finishWait = window.LwcWait?.start(save, { message: "Saving…" });
            save.setAttribute("aria-busy", "true");
            refresh();
            try {
                const saved = await postJson(`${API}/advice/edit`, { accessToken: token, adviceId: advice.id, version: latest.version, story: submitted });
                const updated = saved.updatedDiscussionThread ?? saved.notes.find(post => post.advice?.id === advice.id);
                if (saved.participant.id !== note.participantId || updated?.advice?.id !== advice.id || updated.advice.story !== submitted) {
                    throw new Error("Couldn’t confirm the changes. Your draft is kept.");
                }
                const result = await reconcileDiscussionEdit(saved, note, token, generation);
                if (token !== accessToken || result.participant.id !== note.participantId) {
                    void finishWait?.("idle");
                    return;
                }
                void finishWait?.("success");
                original = submitted;
                const finished = adviceStoryEditors.get(key)?.form === form && textarea.value.trim() === submitted;
                const restoreFocus = finished && (form.contains(document.activeElement) || document.activeElement === document.body);
                if (finished) close();
                errorMessage = "";
                acceptParticipantState(result);
                renderParticipantDiscussion(result);
                if (restoreFocus) focusTrigger();
            } catch (error) {
                void finishWait?.("error");
                errorMessage = messageOf(error);
                if (token === accessToken && hasProperties(error, "status") && error.status === 409) {
                    try { await refreshDiscussionState(); } catch { /* Keep the draft and conflict message offline. */ }
                }
            } finally { save.removeAttribute("aria-busy"); refresh(); }
        });
        adviceStoryEditors.set(key, { form, refresh });
        story.append(form);
        refresh();
        textarea.focus();
    }

    function wireDiscussionControls(root: ParentNode): void {
        root.querySelectorAll<HTMLButtonElement>("[data-edit-post]").forEach(button => {
            if (button.dataset.discussionControlWired) return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                const article = button.closest<HTMLElement>("article[data-feed-key]")!;
                const note = discussionFeedNotes.get(article.dataset.feedKey!);
                if (note && !note.systemPostId && note.participantId === participantState?.participant.id) editDiscussionPost(article, note);
            });
        });
        root.querySelectorAll<HTMLButtonElement>("[data-advice-edit]").forEach(button => {
            if (button.dataset.discussionControlWired) return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                const article = button.closest<HTMLElement>("article[data-feed-key]");
                const note = article && discussionFeedNotes.get(article.dataset.feedKey!);
                const story = article?.querySelector<HTMLElement>(".lmx-advice-story");
                if (note?.advice && note.participantId === participantState?.participant.id && story)
                    editAdviceStory(story, note, note.advice);
            });
        });
        root.querySelectorAll<HTMLAnchorElement>("[data-youtube-video-id]").forEach(card => {
            if (card.dataset.previewWired) return;
            card.dataset.previewWired = "true";
            // Firefox can stop at the first visible line while the play button is offscreen.
            card.addEventListener("focus", () => requestAnimationFrame(() => {
                if (card.matches(":focus-visible")) card.scrollIntoView({ block: "nearest", behavior: "instant" });
            }));
            void hydrateYouTubePreview(card);
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-quick-reply], [data-discussion-fold], [data-discussion-replies-expand], [data-discussion-replies-collapse]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                if (button.hasAttribute("data-discussion-fold")) {
                    const article = button.closest<HTMLElement>("article[data-feed-key]")!;
                    discussionReplyVisibility.set(article.dataset.feedKey!, button.getAttribute("aria-expanded") !== "true");
                    updateDiscussionFold(article);
                    return;
                }
                if (!button.hasAttribute("data-discussion-quick-reply")) {
                    toggleDiscussionHistory(button);
                    if (button.hasAttribute("data-discussion-replies-expand")) {
                        const article = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                        if (article) void acknowledgeDiscussion(article);
                    }
                    return;
                }
                const opener = button.closest("article[data-discussion-post-participant-id]")?.querySelector<HTMLButtonElement>("[data-discussion-reply]");
                if (!opener) return;
                openDiscussionDraft(opener, null, button);
            });
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-copy-link], [data-discussion-reply-to]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                if (button.hasAttribute("data-discussion-copy-link")) void copyDiscussionLink(button);
                else {
                    replyToDiscussionComment(button);
                    const article = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                    const reply = button.closest<HTMLElement>("[data-discussion-reply-id]");
                    if (article && reply?.dataset.discussionReplyId) void acknowledgeDiscussion(article, reply.dataset.discussionReplyId);
                }
            });
        });
        root.querySelectorAll<HTMLElement>("[data-discussion-reply-id]").forEach(reply => {
            if (reply.dataset.discussionReadWired) return;
            reply.dataset.discussionReadWired = "true";
            const readReply = () => {
                const article = reply.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                if (article && reply.dataset.discussionReplyId) void acknowledgeDiscussion(article, reply.dataset.discussionReplyId);
            };
            reply.addEventListener("click", event => {
                if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.defaultPrevented) return;
                const target = event.target instanceof Element ? event.target : null;
                if (target?.closest("[data-discussion-reply-id]") !== reply ||
                    target.closest("a, button, input, textarea, select, summary, [role='button']") ||
                    !window.getSelection()?.isCollapsed) return;
                readReply();
            });
            reply.addEventListener("keydown", event => {
                if (event.key !== "Enter" || event.target !== reply || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
                event.preventDefault();
                readReply();
            });
        });
        root.querySelectorAll<HTMLAnchorElement>("[data-discussion-link]").forEach(link => {
            if (link.dataset.discussionControlWired === "true") return;
            link.dataset.discussionControlWired = "true";
            link.addEventListener("click", followDiscussionLink);
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                openDiscussionReplyComposer(button);
                const article = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                if (article) void acknowledgeDiscussion(article, button.dataset.adviceRootId || undefined);
            });
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-replies-page]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => {
                const original = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                void loadEarlierDiscussionReplies(button).then(loaded => {
                    const article = original?.isConnected ? original : Array.from(document.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id]"))
                        .find(candidate => candidate.dataset.discussionPostParticipantId === original?.dataset.discussionPostParticipantId &&
                            candidate.dataset.discussionPostChallengeDay === original?.dataset.discussionPostChallengeDay &&
                            candidate.dataset.discussionSystemPostId === original?.dataset.discussionSystemPostId);
                    if (loaded && article) void acknowledgeDiscussion(article);
                });
            });
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply-edit]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => openDiscussionReplyEditor(button));
        });
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply-delete]").forEach(button => {
            if (button.dataset.discussionControlWired === "true") return;
            button.dataset.discussionControlWired = "true";
            button.addEventListener("click", () => void deleteDiscussionReply(button));
        });
        root.querySelectorAll<HTMLElement>(".lmx-advice-archive > summary, .lmx-advice-context > summary").forEach(summary => {
            if (summary.dataset.discussionControlWired) return;
            summary.dataset.discussionControlWired = "true";
            summary.addEventListener("click", () => requestAnimationFrame(() => {
                const article = summary.closest<HTMLElement>("article[data-discussion-post-participant-id]");
                if (article && summary.parentElement?.hasAttribute("open")) void acknowledgeDiscussion(article);
            }));
        });
        updateDiscussionUnreadCues();
        restoreActiveDiscussionDraft(root);
        updateDiscussionDraftControls();
    }

    function loadEarlierDiscussionReplies(button: HTMLButtonElement, preservePosition = true): Promise<boolean> {
        const pending = pendingDiscussionReplyPages.get(button);
        if (pending) return pending;

        // Concurrent links can need the same page. One load owns the current button and cursor.
        const load = loadDiscussionReplyPage(button, preservePosition)
            .finally(() => pendingDiscussionReplyPages.delete(button));
        pendingDiscussionReplyPages.set(button, load);
        return load;
    }

    async function loadDiscussionReplyPage(button: HTMLButtonElement, preservePosition: boolean): Promise<boolean> {
        const tokenAtStart = accessToken;
        const ownerAtStart = participantState?.participant.id;
        const article = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
        let anchor = article?.querySelector<HTMLElement>("[data-discussion-reply-id]");
        if (article?.classList.contains("lmx-advice-post")) anchor = Array.from(article.querySelectorAll<HTMLElement>("[data-discussion-reply-id]"))
            .find(reply => { const rect = reply.getBoundingClientRect(); return rect.height > 0 && rect.bottom > 0 && rect.top < innerHeight; }) || anchor;
        const anchorId = anchor?.dataset.discussionReplyId;
        const anchorTop = anchor?.getBoundingClientRect().top;
        const panel = article?.closest<HTMLElement>(".lmx-checkin-dialog-panel");
        const focusedAtStart = document.activeElement;
        let userInterrupted = false;
        const interactionListeners = new AbortController();
        for (const event of ["wheel", "touchmove", "pointerdown", "keydown"])
            document.addEventListener(event, () => { userInterrupted = true; },
                { capture: true, passive: true, signal: interactionListeners.signal });
        const status = article?.querySelector<HTMLElement>(".lmx-discussion-page-status");
        if (status) status.textContent = "";
        const payload: DiscussionReplyPagePayload = {
            accessToken: accessToken || null,
            postParticipantId: String(button.dataset.postParticipantId || ""),
            challengeDay: Number(button.dataset.postChallengeDay),
            beforeCreatedAtUtc: String(button.dataset.beforeCreatedAtUtc || "") || null,
            beforeReplyId: String(button.dataset.beforeReplyId || "") || null,
            systemPostId: String(button.dataset.systemPostId || "") || null
        };
        const remaining = Math.max(0, Number(button.dataset.remainingEarlierReplies) || 0);
        const original = earlierRepliesButtonLabel(remaining);
        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        button.textContent = "Loading replies...";
        if (article) updateDiscussionHistoryControls(article);
        try {
            const page = await postJson(`${API}/discussion/replies/page`, payload);
            if (accessToken !== tokenAtStart || participantState?.participant.id !== ownerAtStart) return false;
            const currentBeforeCreatedAtUtc = String(button.dataset.beforeCreatedAtUtc || "") || null;
            const currentBeforeReplyId = String(button.dataset.beforeReplyId || "") || null;
            if (!button.isConnected ||
                currentBeforeCreatedAtUtc !== payload.beforeCreatedAtUtc ||
                currentBeforeReplyId !== payload.beforeReplyId) return false;
            acceptDiscussionReadContext(page.readContext);
            await updateDiscussionReplyPages(payload, page);
            if (accessToken !== tokenAtStart || participantState?.participant.id !== ownerAtStart) return false;
            if (anchor && !anchor.isConnected && anchorId) anchor = Array.from(article?.querySelectorAll<HTMLElement>("[data-discussion-reply-id]") || [])
                .find(reply => reply.dataset.discussionReplyId === anchorId);
            const stillReading = !userInterrupted &&
                (document.activeElement === focusedAtStart || document.activeElement === document.body);
            if (preservePosition && stillReading && anchor?.isConnected && anchorTop !== undefined) {
                const shift = anchor.getBoundingClientRect().top - anchorTop;
                if (panel) panel.scrollTop += shift;
                else window.scrollBy({ top: shift, behavior: "instant" });
                if (!button.isConnected && focusedAtStart === button) anchor.focus({ preventScroll: true });
            }
            return true;
        } catch (err) {
            button.disabled = false;
            button.removeAttribute("aria-busy");
            button.textContent = `Retry · ${original}`;
            if (status) status.textContent = "Couldn’t load earlier replies. Please try again.";
            return false;
        } finally {
            interactionListeners.abort();
            if (article?.isConnected) updateDiscussionHistoryControls(article);
        }
    }

    async function updateDiscussionReplyPages(payload: DiscussionReplyPagePayload, page: DiscussionReplyPage): Promise<void> {
        const snapshot = currentDiscussionReplySnapshot(payload);
        const cached = discussionReplyCache.get(discussionThreadKey(payload.postParticipantId, payload.challengeDay, payload.systemPostId));
        const latestKnownReplyCount = Math.max(
            snapshot.replyCount,
            cached?.latestKnownReplyCount || 0,
            cached?.byId.size || 0);
        const knownReplies = cached?.byId || new Map(snapshot.replies.map(reply => [reply.id, reply]));
        const latestWindowChanged = page.latestReplyIds.length > 0 &&
            !discussionLatestReplyIdsMatch(knownReplies, page.latestReplyIds);
        if (page.totalCount < latestKnownReplyCount || latestWindowChanged) {
            await refreshDiscussionState();
            return;
        }

        rememberLoadedDiscussionReplies(payload, page.replies);
        document.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id][data-discussion-post-challenge-day]")
            .forEach(article => {
                if (article.dataset.discussionPostParticipantId !== payload.postParticipantId ||
                    Number(article.dataset.discussionPostChallengeDay) !== payload.challengeDay ||
                    (article.dataset.discussionSystemPostId || null) !== payload.systemPostId) return;
                const adviceNote = discussionFeedNotes.get(article.dataset.feedKey || "");
                if (adviceNote?.advice) {
                    const restoreDraftFocus = preserveDiscussionDraftFocus(article);
                    const wrapper = article.querySelector("[data-discussion-replies]");
                    const composer = wrapper?.querySelector<HTMLElement>("[data-discussion-draft]");
                    const composerRoot = composer?.closest<HTMLElement>(".lmx-advice-branch")?.dataset.adviceRootId;
                    const opened = Array.from(article.querySelectorAll<HTMLDetailsElement>("details[open]")).map(details => details.closest<HTMLElement>("[data-advice-root-id]")?.dataset.adviceRootId || "legacy");
                    wrapper?.insertAdjacentHTML("afterend", adviceRepliesHtml(adviceNote));
                    wrapper?.remove();
                    if (composer) {
                        const branch = Array.from(article.querySelectorAll<HTMLElement>(".lmx-advice-branch"))
                            .find(candidate => candidate.dataset.adviceRootId === composerRoot);
                        (branch?.querySelector(".lmx-advice-compose-slot") || article.querySelector(".lmx-discussion-reply-slot"))?.append(composer);
                    }
                    article.querySelectorAll<HTMLDetailsElement>("details").forEach(details => {
                        if (opened.includes(details.closest<HTMLElement>("[data-advice-root-id]")?.dataset.adviceRootId || "legacy")) details.open = true;
                    });
                    wireDiscussionControls(article);
                    restoreDraftFocus();
                    return;
                }
                const replies = article.querySelector<HTMLElement>("[data-discussion-replies]");
                const list = replies?.querySelector<HTMLElement>(".lmx-discussion-reply-list");
                if (!replies || !list) return;
                const currentButton = replies.querySelector<HTMLButtonElement>("[data-discussion-replies-page]");
                const currentBeforeCreatedAtUtc = String(currentButton?.dataset.beforeCreatedAtUtc || "") || null;
                const currentBeforeReplyId = String(currentButton?.dataset.beforeReplyId || "") || null;
                if (!currentButton ||
                    currentBeforeCreatedAtUtc !== payload.beforeCreatedAtUtc ||
                    currentBeforeReplyId !== payload.beforeReplyId) return;
                const pageStatus = replies.querySelector<HTMLElement>(".lmx-discussion-page-status");
                if (pageStatus) pageStatus.textContent = "";
                replies.dataset.discussionTotalReplies = String(page.totalCount);

                const existingIds = new Set(Array.from(
                    list.querySelectorAll<HTMLElement>("[data-discussion-reply-id]"),
                    item => String(item.dataset.discussionReplyId || "")));
                const additions = page.replies.filter(reply => !existingIds.has(reply.id));
                if (additions.length) {
                    list.insertAdjacentHTML("afterbegin", additions.map(reply => discussionReplyHtml(reply, {
                        participantId: payload.postParticipantId, challengeDay: payload.challengeDay, systemPostId: payload.systemPostId
                    })).join(""));
                    wireDiscussionControls(list);
                }

                if (!page.hasEarlier || page.remainingEarlierReplyCount <= 0 || !page.nextBeforeCreatedAtUtc || !page.nextBeforeReplyId) {
                    currentButton.remove();
                    updateDiscussionHistoryControls(article);
                    return;
                }
                currentButton.dataset.beforeCreatedAtUtc = page.nextBeforeCreatedAtUtc;
                currentButton.dataset.beforeReplyId = page.nextBeforeReplyId;
                currentButton.dataset.remainingEarlierReplies = String(page.remainingEarlierReplyCount);
                currentButton.disabled = false;
                currentButton.removeAttribute("aria-busy");
                currentButton.removeAttribute("title");
                currentButton.textContent = earlierRepliesButtonLabel(page.remainingEarlierReplyCount);
                updateDiscussionHistoryControls(article);
            });
    }

    function refreshDiscussionState(): Promise<void> {
        if (discussionStateRefreshPromise) return discussionStateRefreshPromise;
        const generation = stateAcceptanceGeneration;
        const refresh = refreshDiscussionStateCore(generation).finally(() => {
            if (discussionStateRefreshPromise === refresh)
                discussionStateRefreshPromise = null;
        });
        discussionStateRefreshPromise = refresh;
        return refresh;
    }

    async function refreshDiscussionStateCore(generation: number): Promise<void> {
        const token = accessToken;
        const owner = participantState?.participant.id;
        if (token) {
            const result = await postJson(`${API}/participant`, { token });
            if (generation !== stateAcceptanceGeneration || token !== accessToken || participantState?.participant.id !== owner) return;
            acceptParticipantState(result);
            renderParticipantDiscussion(result);
            return;
        }

        const result = await getJson(`${API}/state`);
        if (generation !== stateAcceptanceGeneration || token !== accessToken || participantState?.participant.id !== owner) return;
        acceptPublicState(result);
        renderNotes(publicDiscussionThreads(result), false);
    }

    function persistDiscussionDrafts(): void {
        const owner = participantState?.participant.id;
        if (!owner || discussionDraftOwner !== owner) return;
        try {
            const drafts = Array.from(discussionDrafts.values()).filter(draft => draft.participantId === owner &&
                (discussionDraftHasChanges(draft) || !!draft.error || discussionMutation === draft.key))
                .map(({ photos, photoPreviews: _previews, ...draft }) => ({ ...draft, hadPhotos: !!photos?.length || !!draft.needsPhotos }));
            const key = `lmx-discussion-drafts:${owner}`;
            if (drafts.length) sessionStorage.setItem(key, JSON.stringify({ version: 1, drafts, active: activeDiscussionDraft?.key || null }));
            else sessionStorage.removeItem(key);
            discussionDraftStorageFailed = false;
        } catch {
            discussionDraftStorageFailed = true;
        }
    }

    function readStoredDiscussionDraft(value: unknown, participantId: string): DiscussionDraft | null {
        if (!hasProperties(value, "participantId", "postParticipantId", "challengeDay", "systemPostId", "displayName", "editReplyId",
            "originalBody", "body", "selectionStart", "selectionEnd", "replyId", "submittedBody") || value.participantId !== participantId ||
            typeof value.postParticipantId !== "string" || typeof value.challengeDay !== "number" || !Number.isInteger(value.challengeDay) ||
            !(value.systemPostId === null || typeof value.systemPostId === "string") || typeof value.displayName !== "string" ||
            !(value.editReplyId === null || typeof value.editReplyId === "string") || typeof value.originalBody !== "string" ||
            typeof value.body !== "string" || typeof value.replyId !== "string" || !value.replyId ||
            !(value.submittedBody === null || typeof value.submittedBody === "string")) return null;
        const isAdvice = hasProperties(value, "isAdvice") && value.isAdvice === true;
        const hadPhotos = hasProperties(value, "hadPhotos") && value.hadPhotos === true;
        const recoveringAdvicePhotos = isAdvice && value.submittedBody !== null && hadPhotos;
        const adviceRootId = hasStringProperty(value, "adviceRootId") ? value.adviceRootId : null;
        const key = JSON.stringify(value.editReplyId ? [participantId, "edit", value.editReplyId]
            : [participantId, "reply", value.postParticipantId, String(value.challengeDay), value.systemPostId || "",
                ...(isAdvice || adviceRootId ? [isAdvice ? "advice" : "conversation", adviceRootId || ""] : [])]);
        const bodyLength = value.body.length;
        const position = (offset: unknown) => typeof offset === "number" && Number.isFinite(offset)
            ? Math.max(0, Math.min(Math.floor(offset), bodyLength)) : bodyLength;
        const replyTo = hasProperties(value, "replyTo") && hasProperties(value.replyTo, "displayName", "body") &&
            typeof value.replyTo.displayName === "string" && typeof value.replyTo.body === "string"
            ? { displayName: value.replyTo.displayName, body: value.replyTo.body } : null;
        return {
            key, participantId, postParticipantId: value.postParticipantId, challengeDay: value.challengeDay,
            systemPostId: value.systemPostId, displayName: value.displayName, editReplyId: value.editReplyId,
            originalBody: value.originalBody, body: value.body, selectionStart: position(value.selectionStart), selectionEnd: position(value.selectionEnd),
            replyId: value.replyId.replace(/-/g, ""), submittedBody: value.submittedBody,
            submittedReplyToId: hasStringProperty(value, "submittedReplyToId") ? value.submittedReplyToId : null,
            replyToId: hasStringProperty(value, "replyToId") ? value.replyToId : null,
            replyTo,
            returnReplyId: hasStringProperty(value, "returnReplyId") ? value.returnReplyId : null,
            returnToQuickReply: hasProperties(value, "returnToQuickReply") && value.returnToQuickReply === true,
            isAdvice, adviceRootId,
            needsPhotos: hadPhotos && (!isAdvice || recoveringAdvicePhotos),
            removedPhotoNames: hasProperties(value, "removedPhotoNames") && Array.isArray(value.removedPhotoNames)
                ? value.removedPhotoNames.filter((name): name is string => typeof name === "string").slice(0, MAX_NOTE_PHOTOS) : [],
            recoveringAdvicePhotos,
            ...(hasProperties(value, "originalImages") && Array.isArray(value.originalImages) && value.originalImages.every(isCheckInImage)
                ? { originalImages: value.originalImages.slice(0, MAX_NOTE_PHOTOS) } : {}),
            ...(hasProperties(value, "photoUploads") && Array.isArray(value.photoUploads)
                ? { photoUploads: value.photoUploads.filter((entry): entry is EditPhotoUpload =>
                    hasStringProperty(entry, "hash") && hasStringProperty(entry, "id")).slice(0, MAX_NOTE_PHOTOS) } : {}),
            submittedPhotoSignature: isAdvice && value.submittedBody === null ? ""
                : hasStringProperty(value, "submittedPhotoSignature") ? value.submittedPhotoSignature : "",
            error: value.submittedBody !== null ? "Your last save wasn’t confirmed in this tab. Retry to check it safely." : null
        };
    }

    function restoreDiscussionDrafts(owner: string): void {
        if (discussionDraftOwner === owner) return;
        discussionDraftOwner = owner;
        discardedDiscussionDrafts.clear();
        try {
            const stored: unknown = JSON.parse(sessionStorage.getItem(`lmx-discussion-drafts:${owner}`) || "null");
            if (!hasProperties(stored, "version", "drafts", "active") || stored.version !== 1 || !Array.isArray(stored.drafts)) return;
            for (const value of stored.drafts) {
                const draft = readStoredDiscussionDraft(value, owner);
                if (!draft) continue;
                const saved = findDiscussionReply(draft.editReplyId || draft.replyId);
                if (saved && draft.editReplyId) {
                    const removalPending = saved.images?.some(image => draft.removedPhotoNames?.includes(photoName(image)));
                    if (!draft.needsPhotos && !removalPending &&
                        confirmsDiscussionCaption(draft.originalBody, draft.body.trim(), saved.body)) continue;
                } else if (saved && textareaText(saved.body) === draft.body.trim() && (saved.replyToId || null) === draft.replyToId) continue;
                discussionDrafts.set(draft.key, draft);
            }
            const active = typeof stored.active === "string" ? discussionDrafts.get(stored.active) : null;
            if (active) {
                const post = discussionPermalink({ participantId: active.postParticipantId, challengeDay: active.challengeDay, systemPostId: active.systemPostId });
                const postHash = new URL(post, location.origin).hash;
                if (!location.hash || location.hash === "#discussion" || location.hash === postHash || location.hash.startsWith(`${postHash}/`)) {
                    activeDiscussionDraft = { key: active.key, surface: "notes" };
                    if (!location.hash) {
                        const hash = active.editReplyId ? `${postHash}/reply/${encodeURIComponent(active.editReplyId)}` : postHash;
                        history.replaceState(history.state, "", `${location.pathname}${location.search}${hash}`);
                    }
                }
            }
        } catch {
            // Corrupt or unavailable storage must not prevent participation.
            discussionDraftStorageFailed = true;
        }
    }

    function renderDiscussionDiscardUndo(threads: readonly HTMLElement[] = Array.from(document.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id]"))): void {
        threads.forEach(thread => {
            const surface = discussionDraftSurface(thread);
            const entry = Array.from(discardedDiscussionDrafts.values()).find(draft => draft.participantId === participantState?.participant.id &&
                discussionDraftThread(draft, surface) === thread);
            let feedback = thread.querySelector<HTMLElement>("[data-discussion-discard-undo]");
            if (!entry) { feedback?.remove(); return; }
            if (!feedback) {
                feedback = document.createElement("div");
                feedback.className = "lmx-discussion-feedback lmx-discussion-undo";
                feedback.dataset.discussionDiscardUndo = entry.key;
                feedback.setAttribute("role", "status");
                feedback.innerHTML = '<span>Draft discarded.</span><button type="button" class="lmx-discussion-quiet-action">Undo</button>';
                thread.append(feedback);
                const undo = feedback.querySelector<HTMLButtonElement>("button")!;
                undo.addEventListener("click", () => {
                    const draft = discardedDiscussionDrafts.get(feedback!.dataset.discussionDiscardUndo || "");
                    const current = draft && discussionDrafts.get(draft.key);
                    if (!draft || discussionMutation || (current && discussionDraftHasChanges(current))) return;
                    closeDiscussionDraft();
                    discussionDrafts.set(draft.key, draft);
                    discardedDiscussionDrafts.delete(draft.key);
                    updateDiscussionDraftControls();
                    ensureDiscussionEditDraftButtons(document);
                    const opener = discussionDraftButton(draft, surface);
                    if (opener) openDiscussionDraft(opener, draft.editReplyId ? findDiscussionReply(draft.editReplyId) : null);
                });
            }
            feedback.dataset.discussionDiscardUndo = entry.key;
            const current = discussionDrafts.get(entry.key);
            feedback.querySelector<HTMLButtonElement>("button")!.disabled = !!discussionMutation || !!(current && discussionDraftHasChanges(current));
        });
    }

    function refreshDiscussionDraftQuote(draft: DiscussionDraft): void {
        if (!draft.replyToId) return;
        const key = discussionPermalink({ participantId: draft.postParticipantId, challengeDay: draft.challengeDay, systemPostId: draft.systemPostId });
        const thread = discussionFeedNotes.get(key);
        const parent = thread?.replies?.find(reply => reply.id === draft.replyToId)
            ?? thread?.advice?.replies.find(reply => reply.id === draft.replyToId);
        // A resumed draft can carry an older quote. Only infer removal when
        // the thread contains its entire history; earlier pages may be unloaded.
        if (parent) draft.replyTo = parent.isDeleted ? null : { displayName: parent.displayName, body: parent.body };
        else if (thread?.replies && thread.replyCount === thread.replies.length) draft.replyTo = null;
    }

    function updateDiscussionComposerContext(composer: HTMLElement, draft: DiscussionDraft): void {
        const label = composer.querySelector<HTMLElement>(".lmx-discussion-composer-heading label");
        const recipient = draft.replyToId ? draft.replyTo?.displayName : draft.displayName;
        if (label) label.textContent = draft.editReplyId ? "Edit reply" : recipient ? `Reply to ${recipient}` : "Reply";
        const context = composer.querySelector<HTMLElement>("[data-discussion-compose-context]");
        if (!context) return;
        const textarea = composer.querySelector<HTMLTextAreaElement>("textarea")!;
        const contextTextId = `${textarea.id}-context-text`;
        textarea.setAttribute("aria-describedby", `${textarea.id}-count${draft.replyToId ? ` ${contextTextId}` : ""}`);
        context.hidden = !draft.replyToId;
        const quote = discussionQuoteText(draft.replyTo);
        const signature = JSON.stringify([draft.replyToId, draft.replyTo, draft.editReplyId]);
        if (context.dataset.context !== signature) {
            context.dataset.context = signature;
            context.innerHTML = `<i class="fas fa-reply" aria-hidden="true"></i><span id="${escAttr(contextTextId)}">${esc(quote)}</span>
                ${draft.editReplyId ? "" : '<button type="button" class="lmx-discussion-composer-close" aria-label="Remove reply context" title="Reply to the thread">&times;</button>'}`;
            context.querySelector("button")?.addEventListener("click", () => {
                if (discussionMutation === draft.key) return;
                draft.replyToId = null;
                draft.replyTo = null;
                updateDiscussionDraftControls();
                composer.querySelector<HTMLTextAreaElement>("textarea")?.focus({ preventScroll: true });
            });
        }
        context.title = quote;
        const remove = context.querySelector<HTMLButtonElement>("button");
        if (remove) remove.disabled = discussionMutation === draft.key;
    }

    function beginDiscussionSignInRecovery(draft: DiscussionDraft): void {
        discussionSignInRecovery = { key: draft.key, participantId: draft.participantId };
        activeDiscussionDraft = { key: draft.key, surface: "notes" };
        persistDiscussionDrafts();
        accessToken = null;
        safeStorageRemove(STORAGE_KEY);
        participantState = null;
        profileTimeZoneDraft = null;
        accessLoading = false;
        accessTab = "signin";
        renderAll();
        setStatus("lmxResendStatus", "Sign in to continue your reply. Your draft is kept in this tab.", false);
        const email = requiredInput("lmxResendEmail");
        email.focus({ preventScroll: true });
        email.scrollIntoView({ block: "nearest", behavior: "instant" });
    }

    function wireDiscussionRecovery(): void {
        window.addEventListener("pagehide", persistDiscussionDrafts);
        window.addEventListener("storage", async event => {
            const recovery = discussionSignInRecovery;
            if (!recovery || event.key !== STORAGE_KEY || !event.newValue || event.newValue === accessToken) return;
            const token = event.newValue;
            accessToken = token;
            let state: ParticipantState;
            try {
                state = await postJson(`${API}/participant`, { token });
            } catch {
                if (accessToken === token && discussionSignInRecovery === recovery)
                    setStatus("lmxResendStatus", "Sign-in couldn’t be restored yet. Your draft is kept; try signing in again.", true);
                return;
            }
            if (accessToken !== token || discussionSignInRecovery !== recovery) return;
            acceptParticipantState(state);
            discussionSignInRecovery = null;
            if (state.participant.id !== recovery.participantId) { renderAll(); return; }
            const draft = discussionDrafts.get(recovery.key);
            if (!draft) { renderAll(); return; }
            draft.error = null;
            draft.errorKind = null;
            activeDiscussionDraft = { key: draft.key, surface: "notes" };
            const hash = new URL(discussionPermalink({ participantId: draft.postParticipantId, challengeDay: draft.challengeDay,
                systemPostId: draft.systemPostId }), location.origin).hash;
            history.replaceState(history.state, "", `${location.pathname}${location.search}${hash}`);
            renderAll();
            await navigateDiscussion(hash);
            updateDiscussionDraftControls();
        });
    }

    function discussionDraftKey(button: HTMLButtonElement): string {
        const participantId = participantState?.participant.id || "";
        const replyId = button.hasAttribute("data-discussion-reply-edit")
            ? button.dataset.discussionEditId || button.closest<HTMLElement>("[data-discussion-reply-id]")?.dataset.discussionReplyId : null;
        return JSON.stringify(replyId
            ? [participantId, "edit", replyId]
            : [participantId, "reply", button.dataset.postParticipantId, button.dataset.postChallengeDay, button.dataset.systemPostId || "",
                ...(button.dataset.isAdvice === "true" || button.dataset.adviceRootId ? [button.dataset.isAdvice === "true" ? "advice" : "conversation", button.dataset.adviceRootId || ""] : [])]);
    }

    function discussionDraftSurface(element: Element): string {
        return element.closest("#lmxNotes") ? "notes" : "checkin";
    }

    function isDiscussionDraftThread(note: ParticipantNote, draft: DiscussionDraft): boolean {
        return draft.systemPostId ? note.systemPostId === draft.systemPostId
            : !note.systemPostId && note.participantId === draft.postParticipantId && note.challengeDay === draft.challengeDay;
    }

    function hasUnpublishedDiscussionWork(): boolean {
        return Array.from(discussionPostEditors.values()).some(form => form.hasAttribute("data-dirty")) ||
            Array.from(adviceStoryEditors.values()).some(editor => editor.form.hasAttribute("data-dirty")) ||
            Array.from(discussionDrafts.values()).some(draft => draft.participantId === participantState?.participant.id &&
            (discussionDraftHasChanges(draft) || discussionMutation === draft.key));
    }

    function renderPendingPhotoPreviews(
        previews: Element, photos: File[], previous: PendingPhotoPreview[] = [],
        removeAttribute: string, removePhoto: (index: number) => void
    ): PendingPhotoPreview[] {
        // Selections append in order. Keep surviving buttons, decodes and object
        // URLs intact, even when the drop adds only duplicates.
        for (const item of previous) {
            if (item.figure.parentElement === previews && photos.includes(item.file)) continue;
            disposePhotoPreview(item);
        }

        return photos.map((photo, index) => {
            const kept = previous.find(item => item.file === photo && item.figure.parentElement === previews);
            if (kept) {
                if (kept.remove.getAttribute(removeAttribute) !== String(index)) kept.remove.setAttribute(removeAttribute, String(index));
                return kept;
            }
            const url = LwcUploadPhoto.isHeic(photo) ? "" : URL.createObjectURL(photo);
            const figure = document.createElement("figure");
            figure.className = "lmx-pending-photo";
            figure.innerHTML = `<div class="lmx-pending-photo-frame">
                <button class="lmx-note-photo is-local-photo" type="button" ${url ? `data-photo-src="${escAttr(url)}"` : 'disabled aria-busy="true"'}
                    aria-label="${escAttr(`Preview ${photo.name}`)}" title="${escAttr(photo.name)}">
                    <img ${url ? `src="${escAttr(url)}"` : ""} alt="" decoding="async">
                </button>
                <button type="button" class="lmx-note-photo-remove" ${removeAttribute}="${index}" title="Remove photo" aria-label="${escAttr(`Remove ${photo.name}`)}">
                    <i class="fas fa-xmark" aria-hidden="true"></i>
                </button>
            </div>
            <figcaption>${esc(photo.name)}</figcaption>`;
            const remove = figure.querySelector<HTMLButtonElement>(".lmx-note-photo-remove")!;
            remove.addEventListener("click", () => removePhoto(Number(remove.getAttribute(removeAttribute))));
            previews.append(figure);
            const item = { file: photo, figure, remove, url };
            if (url) return item;
            const button = figure.querySelector<HTMLButtonElement>(".is-local-photo")!;
            void prepareNotePhotoFile(photo).then(prepared => {
                // Earlier photos can be removed while this file is decoding.
                if (!button.isConnected) return;
                item.url = URL.createObjectURL(prepared);
                button.querySelector("img")!.src = item.url;
                button.dataset.photoSrc = item.url;
                button.disabled = false;
            }).catch(() => {
                figure.querySelector("figcaption")!.textContent = `${photo.name} · ${LwcUploadPhoto.recovery}`;
            }).finally(() => button.removeAttribute("aria-busy"));
            return item;
        });
    }

    function revokeDiscussionPhotoPreviews(draft: DiscussionDraft): void {
        draft.photoPreviews?.forEach(disposePhotoPreview);
        draft.photoPreviews = [];
    }

    function renderDiscussionPhotoPreviews(composer: HTMLElement, draft: DiscussionDraft): void {
        const previews = composer.querySelector<HTMLElement>("[data-reply-photo-previews]");
        if (!previews) return;
        draft.photoPreviews = renderPendingPhotoPreviews(previews, draft.photos || [], draft.photoPreviews, "data-remove-reply-photo", index => {
            if (discussionMutation === draft.key) return;
            draft.photos = (draft.photos || []).filter((_, position) => position !== index);
            composer.querySelector<HTMLElement>("[data-reply-photo-feedback]")!.textContent = "";
            renderDiscussionPhotoPreviews(composer, draft);
            updateDiscussionDraftControls();
            focusPhotoAction(composer, index);
        });
    }

    const replyMediaHint = "Photos and links unlock here 24 hours after you confirm your email.";

    function replyMediaLocked(draft: DiscussionDraft): boolean {
        return !!participantState?.replyMediaWaitSeconds && draft.postParticipantId !== participantState.participant.id;
    }

    function hasBlockedReplyMedia(draft: DiscussionDraft): boolean {
        if (!replyMediaLocked(draft)) return false;
        if (draft.photos?.length) return true;
        // Mirror ReplyLink on the server for immediate feedback while typing.
        const body = draft.body.trim();
        if (body === draft.originalBody) return false;
        return /(?:^|[^\p{L}\p{N}_@])(?:(?:https?:|ftp:)?\/\/|www\.|mailto:)[^\s<>"']/iu.test(body)
            || /(?:^|[^\p{L}\p{N}_@])[\p{L}\p{N}][\p{L}\p{N}-]{0,62}\.(?:\p{L}{2,}|xn--[a-z0-9-]+)(?:$|[^\p{L}\p{N}_-])/iu.test(body)
            || /(?:^|[^\p{L}\p{N}_@])(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b/u.test(body);
    }

    function wireDiscussionDraftPhotos(composer: HTMLElement, draft: DiscussionDraft): void {
        const input = composer.querySelector<HTMLInputElement>("[data-reply-photos]")!;
        const explainLock = () => {
            if (!replyMediaLocked(draft)) return false;
            updateControlText(composer.querySelector<HTMLElement>("[data-reply-media-hint]")!, replyMediaHint);
            return true;
        };
        const add = (files: File[]) => {
            if (discussionMutation === draft.key || explainLock()) return;
            const active = document.activeElement;
            const selection = selectDiscussionPhotos(draft.photos || [], files, MAX_NOTE_PHOTOS - keptReplyPhotos(draft).length);
            draft.photos = selection.photos;
            if (draft.photos.length) draft.needsPhotos = false;
            composer.querySelector<HTMLElement>("[data-reply-photo-feedback]")!.textContent = selection.feedback;
            renderDiscussionPhotoPreviews(composer, draft);
            updateDiscussionDraftControls();
            if (active?.matches("[data-reply-photo-button]:disabled")) focusPhotoAction(composer);
            else revealActionCardFocus(composer);
        };
        composer.querySelector("[data-reply-photo-button]")!.addEventListener("click", () => {
            if (!explainLock()) input.click();
        });
        input.addEventListener("change", () => { add(Array.from(input.files || [])); input.value = ""; });
        // Enlarging text can move an open reply below the viewport without a
        // window resize. Watch just the focused caption, never the thread.
        const caption = composer.querySelector("textarea")!;
        const resize = new ResizeObserver(() => {
            if (document.activeElement === caption) revealActionCardFocus(composer);
        });
        caption.addEventListener("focus", () => resize.observe(caption));
        caption.addEventListener("blur", () => resize.disconnect());
        composer.addEventListener("focusin", event => {
            if (event.target instanceof HTMLButtonElement &&
                event.target.matches(".lmx-note-photo-remove, .lmx-note-photo, .lmx-discussion-add-photo")) revealActionCardFocus(composer);
        });
        wireDiscussionPhotoTransfer(composer, add, () => discussionMutation !== draft.key && !explainLock());
        renderDiscussionPhotoPreviews(composer, draft);
    }

    async function discussionPhotoHash(photo: File): Promise<string> {
        const hash = await crypto.subtle.digest("SHA-256", await photo.arrayBuffer());
        return Array.from(new Uint8Array(hash), byte => byte.toString(16).padStart(2, "0")).join("");
    }

    async function postDiscussionDraft(draft: DiscussionDraft, payload: DiscussionReplyPayload): Promise<ParticipantState> {
        const prepared = await Promise.all((draft.photos || []).map(prepareNotePhotoFile));
        const hashes = await Promise.all(prepared.map(discussionPhotoHash));
        const signature = hashes.join(":");
        if (draft.submittedPhotoSignature !== undefined && draft.submittedPhotoSignature !== signature) {
            if (draft.recoveringAdvicePhotos)
                throw Object.assign(new Error("Reattach the same photos in the same order to check your last save."), { status: 400 });
            draft.replyId = createDiscussionReplyId();
            payload.replyId = draft.replyId;
        }
        draft.submittedPhotoSignature = signature;
        persistDiscussionDrafts();
        if (!prepared.length) return postJson(`${API}/discussion/replies`, payload);
        const form = new FormData();
        for (const [key, value] of Object.entries(payload)) if (value !== null) form.append(key, String(value));
        prepared.forEach(photo => form.append("photos", photo, photo.name));
        return postForm(`${API}/discussion/replies`, form);
    }

    function discussionDraftHasChanges(draft: DiscussionDraft): boolean {
        return draft.body !== draft.originalBody || !!draft.photos?.length || !!draft.needsPhotos || !!draft.removedPhotoNames?.length;
    }

    function discussionDraftArchived(draft: DiscussionDraft, advice: AdviceThread | null | undefined): boolean {
        if (advice?.withdrawn || advice && !draft.isAdvice && !draft.adviceRootId) return true;
        if (!draft.adviceRootId || advice?.activeAdviceReplyId === draft.adviceRootId) return false;
        // The advice itself remains editable; its archived conversation is read-only.
        const edited = draft.editReplyId ? findDiscussionReply(draft.editReplyId) : null;
        return !edited?.isAdvice || !!edited.isDeleted;
    }

    function discussionDraftCanSubmit(draft: DiscussionDraft, mediaBlocked = hasBlockedReplyMedia(draft)): boolean {
        if (mediaBlocked) return false;
        if (unavailableDiscussionThreads.has(discussionPermalink({ participantId: draft.postParticipantId,
            challengeDay: draft.challengeDay, systemPostId: draft.systemPostId }))) return false;
        const advice = Array.from(discussionFeedNotes.values()).find(note => isDiscussionDraftThread(note, draft))?.advice;
        if (discussionDraftArchived(draft, advice)) return false;
        if (draft.isAdvice && !canGiveDiscussionAdvice(advice, draft.postParticipantId)) return false;
        const hasPhotos = !!draft.photos?.length || keptReplyPhotos(draft).length > 0;
        const body = draft.body.trim();
        return !draft.needsPhotos && body.length <= discussionCharacterLimit(draft.originalBody) && (!!body || hasPhotos) &&
            (body !== draft.originalBody || !!draft.photos?.length || !!draft.removedPhotoNames?.length);
    }

    function keptReplyPhotos(draft: DiscussionDraft): CheckInImage[] {
        if (!draft.editReplyId) return [];
        const saved = draft.originalImages ?? findDiscussionReply(draft.editReplyId)?.images ?? [];
        return saved.filter(image => !draft.removedPhotoNames?.includes(photoName(image)));
    }

    function discussionDraftButton(draft: DiscussionDraft, surface: string, root: ParentNode = document): HTMLButtonElement | null {
        return Array.from(root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply], [data-discussion-reply-edit]"))
            .find(button => discussionDraftKey(button) === draft.key && discussionDraftSurface(button) === surface) || null;
    }

    function discussionDraftThread(draft: DiscussionDraft, surface: string, root: ParentNode = document): HTMLElement | null {
        const selector = draft.systemPostId
            ? `article[data-discussion-system-post-id="${CSS.escape(draft.systemPostId)}"]`
            : `article[data-discussion-post-participant-id="${CSS.escape(draft.postParticipantId)}"][data-discussion-post-challenge-day="${draft.challengeDay}"]`;
        const onSurface = (thread: HTMLElement) => discussionDraftSurface(thread) === surface && (!!draft.systemPostId || !thread.dataset.discussionSystemPostId);
        if (root instanceof HTMLElement && root.matches(selector) && onSurface(root)) return root;
        return Array.from(root.querySelectorAll<HTMLElement>(selector)).find(onSurface) || null;
    }

    // An edit can outlive the latest-replies window. Keep its draft reachable without
    // inserting an unverified old reply into the authoritative reply list or count.
    function ensureDiscussionEditDraftButtons(root: ParentNode): void {
        root.querySelectorAll<HTMLButtonElement>("[data-advice-draft-resume]").forEach(button => {
            const draft = discussionDrafts.get(discussionDraftKey(button));
            if (!draft || !discussionDraftHasChanges(draft)) button.remove();
        });
        for (const draft of discussionDrafts.values()) {
            if ((!draft.adviceRootId && !draft.isAdvice) || draft.editReplyId || draft.participantId !== participantState?.participant.id || !discussionDraftHasChanges(draft)) continue;
            const thread = discussionDraftThread(draft, "notes", root);
            if (!thread || discussionDraftButton(draft, "notes", thread)) continue;
            const button = document.createElement("button");
            button.type = "button";
            button.className = "lmx-discussion-reply";
            button.setAttribute("data-discussion-reply", "");
            button.dataset.postParticipantId = draft.postParticipantId;
            button.dataset.postChallengeDay = String(draft.challengeDay);
            if (draft.adviceRootId) button.dataset.adviceRootId = draft.adviceRootId;
            if (draft.isAdvice) {
                button.dataset.isAdvice = "true";
                button.setAttribute("data-advice-draft-resume", "");
            }
            button.dataset.postDisplayName = draft.displayName;
            button.textContent = draft.isAdvice ? "Resume advice draft" : "Resume earlier conversation draft";
            button.addEventListener("click", () => openDiscussionDraft(button, null));
            thread.querySelector(".lmx-discussion-reply-slot")?.before(button);
        }
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-edit-id]").forEach(button => {
            const draft = discussionDrafts.get(discussionDraftKey(button));
            const thread = button.closest("article[data-discussion-post-participant-id]");
            if (!draft || Array.from(thread?.querySelectorAll<HTMLElement>("[data-discussion-reply-id]") || [])
                .some(item => item.dataset.discussionReplyId === draft.editReplyId)) button.remove();
        });
        for (const draft of discussionDrafts.values()) {
            if (!draft.editReplyId || draft.participantId !== participantState?.participant.id) continue;
            for (const surface of ["notes", "checkin"]) {
                const thread = discussionDraftThread(draft, surface, root);
                if (!thread || discussionDraftButton(draft, surface, thread)) continue;
                const button = document.createElement("button");
                button.type = "button";
                button.className = "lmx-discussion-reply lmx-discussion-edit-resume";
                button.setAttribute("data-discussion-reply-edit", "");
                button.dataset.discussionEditId = draft.editReplyId;
                button.addEventListener("click", () => openDiscussionReplyEditor(button));
                thread.querySelector(".lmx-discussion-reply-slot")?.before(button);
            }
        }
    }

    function openDiscussionReplyComposer(button: HTMLButtonElement): void {
        if (button.dataset.adviceRootId && button.closest("[data-discussion-reply-id]") && button.getAttribute("aria-expanded") !== "true")
            replyToDiscussionComment(button);
        else openDiscussionDraft(button, null);
    }

    function replyToDiscussionComment(button: HTMLButtonElement): void {
        const replyId = button.closest<HTMLElement>("[data-discussion-reply-id]")?.dataset.discussionReplyId || "";
        const reply = findDiscussionReply(replyId);
        const thread = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
        const branch = reply?.adviceRootId ? Array.from(thread?.querySelectorAll<HTMLElement>(".lmx-advice-branch") || [])
            .find(candidate => candidate.dataset.adviceRootId === reply.adviceRootId) : null;
        const opener = (branch || thread)?.querySelector<HTMLButtonElement>("[data-discussion-reply]");
        if (!reply || !opener || !participantState || !accessToken) return;
        const key = discussionDraftKey(opener);
        if (activeDiscussionDraft?.key !== key || activeDiscussionDraft.surface !== discussionDraftSurface(button))
            openDiscussionDraft(opener, null, button);
        const draft = discussionDrafts.get(key);
        const textarea = thread?.querySelector<HTMLTextAreaElement>("[data-discussion-reply-composer] textarea");
        if (!draft || !textarea) return;
        if (discussionMutation !== key) {
            draft.returnReplyId = reply.id;
            draft.returnToQuickReply = false;
            discussionDraftSlot(thread, draft);
            draft.replyToId = reply.id;
            draft.replyTo = { displayName: reply.displayName, body: reply.body };
        }
        if (discussionMutation !== key && reply.participantId !== participantState.participant.id) {
            draft.notice = null;
            const participants = challengeParticipants();
            const recipient = participants.find(row => row.participantId === reply.participantId);
            const unique = recipient && participants.filter(row =>
                row.displayName.trim().toLocaleLowerCase() === recipient.displayName.trim().toLocaleLowerCase()).length === 1;
            const mentioned = mentionedParticipantIds(draft.body, mentionableParticipants());
            if (!unique) draft.notice = "A unique @mention isn’t available for this participant.";
            else if (!mentioned.has(reply.participantId)) {
                const prefix = `@${recipient.displayName} `;
                if (mentioned.size >= MAX_NOTE_MENTIONS) draft.notice = "Five-participant mention limit reached. Your draft is unchanged.";
                else if ((prefix + draft.body).trim().length > discussionCharacterLimit(draft.originalBody)) draft.notice = "Make room in your draft to add this @mention.";
                else {
                    draft.body = prefix + draft.body;
                    draft.selectionStart += prefix.length;
                    draft.selectionEnd += prefix.length;
                    if (draft.body.trim() !== draft.submittedBody) draft.error = null;
                    textarea.value = draft.body;
                    textarea.setSelectionRange(draft.selectionStart, draft.selectionEnd);
                }
            }
        }
        updateDiscussionDraftControls();
        focusDiscussionComposer(textarea);
    }

    function focusDiscussionComposer(textarea: HTMLTextAreaElement): void {
        textarea.focus({ preventScroll: true });
        const editor = textarea.closest<HTMLElement>("[data-discussion-draft]")!;
        const fits = editor.offsetHeight + 130 < (window.visualViewport?.height ?? innerHeight);
        (fits ? editor : textarea).scrollIntoView({ block: "nearest", behavior: "instant" });
    }

    function openDiscussionReplyEditor(button: HTMLButtonElement): void {
        const draft = discussionDrafts.get(discussionDraftKey(button));
        if (draft?.editReplyId && draft.participantId === participantState?.participant.id) {
            openDiscussionDraft(button, null);
            return;
        }
        const reply = findDiscussionReply(String(button.closest<HTMLElement>("[data-discussion-reply-id]")?.dataset.discussionReplyId || ""));
        if (reply && reply.participantId === participantState?.participant.id) openDiscussionDraft(button, reply);
    }

    function openDiscussionDraft(button: HTMLButtonElement, reply: DiscussionReply | null, source: HTMLButtonElement = button): void {
        if (!participantState || !accessToken) return;
        const key = discussionDraftKey(button);
        const surface = discussionDraftSurface(button);
        const alreadyOpen = activeDiscussionDraft?.key === key && activeDiscussionDraft.surface === surface &&
            button.getAttribute("aria-expanded") === "true";
        closeDiscussionDraft();
        if (alreadyOpen) return;

        let draft = discussionDrafts.get(key);
        if (!draft) {
            const thread = button.closest<HTMLElement>("article[data-discussion-post-participant-id]");
            const body = textareaText(reply?.body);
            draft = {
                key, participantId: participantState.participant.id,
                postParticipantId: String(thread?.dataset.discussionPostParticipantId || ""),
                challengeDay: Number(thread?.dataset.discussionPostChallengeDay),
                systemPostId: String(thread?.dataset.discussionSystemPostId || "") || null,
                displayName: String(button.dataset.postDisplayName || "participant"),
                editReplyId: reply?.id || null, originalBody: body, body,
                ...(reply ? { originalImages: reply.images || [] } : {}),
                selectionStart: body.length, selectionEnd: body.length,
                replyId: createDiscussionReplyId(), submittedBody: null, error: null,
                replyToId: reply?.replyToId || null, replyTo: reply?.replyTo || null,
                isAdvice: !reply && button.dataset.isAdvice === "true", adviceRootId: reply?.adviceRootId || button.dataset.adviceRootId || null
            };
            discussionDrafts.set(key, draft);
        }
        activeDiscussionDraft = { key, surface };
        draft.returnReplyId = source.closest<HTMLElement>("[data-discussion-reply-id]")?.dataset.discussionReplyId || null;
        draft.returnToQuickReply = source.hasAttribute("data-discussion-quick-reply");
        mountDiscussionDraft(button, draft);
        updateDiscussionDraftControls();
        const textarea = document.querySelector<HTMLTextAreaElement>("[data-discussion-draft] textarea");
        if (textarea && !source.hasAttribute("data-discussion-reply-to")) focusDiscussionComposer(textarea);
    }

    function closeDiscussionDraft(): void {
        document.querySelectorAll<HTMLElement>("[data-discussion-draft]").forEach(composer => {
            const item = composer.closest<HTMLElement>("[data-discussion-reply-id]");
            item?.querySelector<HTMLElement>("[data-discussion-reply-body]")?.removeAttribute("hidden");
            composer.parentElement?.setAttribute("hidden", "");
            composer.remove();
        });
        if (activeDiscussionDraft) {
            const draft = discussionDrafts.get(activeDiscussionDraft.key);
            if (draft) revokeDiscussionPhotoPreviews(draft);
            if (draft && !discussionDraftHasChanges(draft) && !draft.error && discussionMutation !== draft.key)
                discussionDrafts.delete(draft.key);
        }
        activeDiscussionDraft = null;
        updateDiscussionDraftControls();
    }

    function discussionDraftSlot(article: HTMLElement | null, draft: DiscussionDraft): HTMLElement | null {
        const item = draft.editReplyId ? Array.from(article?.querySelectorAll<HTMLElement>("[data-discussion-reply-id]") || [])
            .find(reply => reply.dataset.discussionReplyId === draft.editReplyId) : null;
        const branch = draft.adviceRootId ? Array.from(article?.querySelectorAll<HTMLElement>(".lmx-advice-branch") || [])
            .find(candidate => candidate.dataset.adviceRootId === draft.adviceRootId) : null;
        // Move the existing slot, not the textarea or its draft, to keep selection and uploads.
        if (article && !draft.editReplyId && !draft.adviceRootId && !draft.isAdvice) {
            const slot = article.querySelector<HTMLElement>(".lmx-discussion-reply-slot");
            const replies = article.querySelector<HTMLElement>(":scope > [data-discussion-replies]");
            const parent = draft.returnReplyId && replies?.querySelector<HTMLElement>(
                `[data-discussion-reply-id="${CSS.escape(draft.returnReplyId)}"]`);
            if (slot && replies) {
                if (parent) {
                    if (parent.nextElementSibling !== slot) parent.after(slot);
                } else if (draft.returnToQuickReply) article.querySelector("[data-discussion-quick-reply]")?.after(slot);
                else replies.before(slot);
            }
            return slot;
        }
        return item?.querySelector<HTMLElement>("[data-discussion-reply-editor-slot]") ||
            branch?.querySelector<HTMLElement>(".lmx-advice-compose-slot") ||
            (draft.isAdvice ? article?.querySelector<HTMLElement>(".lmx-advice-entry-slot") : null) ||
            article?.querySelector<HTMLElement>(".lmx-discussion-reply-slot") || null;
    }

    function revealDiscussionDraftSlot(slot: HTMLElement): void {
        for (let archive = slot.closest<HTMLDetailsElement>("details"); archive;
            archive = archive.parentElement?.closest<HTMLDetailsElement>("details") || null) archive.open = true;
    }

    function mountDiscussionDraft(button: HTMLButtonElement, draft: DiscussionDraft): void {
        const editing = !!draft.editReplyId;
        const simpleAdvice = !!draft.isAdvice && !editing && !draft.recoveringAdvicePhotos;
        const editedReply = draft.editReplyId ? findDiscussionReply(draft.editReplyId) : null;
        const savedPhotos = draft.originalImages ?? editedReply?.images ?? [];
        const photoPicker = !simpleAdvice && (!editedReply?.isAdvice || savedPhotos.length > 0);
        const surface = discussionDraftSurface(button);
        const slot = discussionDraftSlot(button.closest<HTMLElement>("article[data-discussion-post-participant-id]"), draft);
        if (!slot || slot.querySelector("[data-discussion-draft]")) return;
        revealDiscussionDraftSlot(slot);
        if (editing) slot.closest("[data-discussion-reply-id]")?.querySelector<HTMLElement>("[data-discussion-reply-body]")?.setAttribute("hidden", "");
        const inputId = `lmx-discussion-draft-${draft.replyId}`;
        slot.hidden = false;
        slot.innerHTML = `<div class="lmx-discussion-reply-composer${editing ? " lmx-discussion-reply-editor" : simpleAdvice ? " lmx-advice-composer" : ""}"
                ${editing ? "data-discussion-reply-editor" : "data-discussion-reply-composer"} data-discussion-draft="${escAttr(draft.key)}">
            ${simpleAdvice ? "" : `<div class="lmx-discussion-composer-heading">
                <label for="${inputId}">${editing ? "Edit reply" : draft.isAdvice ? "Your advice" : `Reply to ${esc(draft.displayName)}`}</label>
                <button class="lmx-discussion-composer-close" type="button" data-reply-action="close"
                    aria-label="Close ${editing ? "reply edit" : "reply draft"}" title="Close and keep draft">
                    <i class="fas fa-xmark" aria-hidden="true"></i>
                </button>
            </div>`}
            ${simpleAdvice ? "" : '<div class="lmx-discussion-context" data-discussion-compose-context hidden></div>'}
            <div class="lmx-mention-field">
                <textarea id="${inputId}" data-character-limit="${discussionCharacterLimit(draft.originalBody)}" rows="3" ${simpleAdvice ? 'aria-label="Your advice"' : 'placeholder="Write a reply or mention @Name"'}
                    data-mention-input role="combobox" aria-autocomplete="list" aria-haspopup="listbox"
                    aria-expanded="false" aria-controls="${inputId}-mentions" aria-describedby="${inputId}-count ${inputId}-media"></textarea>
                <div id="${inputId}-mentions" class="lmx-mention-options" role="listbox" aria-label="Mention a participant" hidden></div>
            </div>
            ${editing ? editableSavedPhotosHtml(savedPhotos, inputId, draft.removedPhotoNames) : ""}
            <div class="lmx-photo-feedback" id="${inputId}-media" data-reply-media-hint role="status"></div>
            ${photoPicker ? '<div class="lmx-note-photo-grid pending" data-reply-photo-previews></div><div class="lmx-photo-feedback" data-reply-photo-feedback role="status" aria-live="polite"></div>' : ""}
            <div class="lmx-status" role="status" aria-live="polite"></div>
            ${simpleAdvice ? "" : '<button class="lmx-discussion-replies-toggle" type="button" data-advice-retarget hidden>Move draft to the active conversation</button>'}
            <div class="lmx-discussion-reply-actions">
                ${simpleAdvice ? `<span class="lmx-discussion-composer-meta" id="${inputId}-count" data-reply-count></span>` : ""}
                ${simpleAdvice ? "" : `<span class="lmx-discussion-compose-tools">
                    ${photoPicker ? `<button class="lmx-discussion-quiet-action lmx-discussion-add-photo" type="button" data-reply-photo-button
                        title="Add photos (or paste or drop an image)" aria-label="Add photos"><i class="fas fa-image" aria-hidden="true"></i></button>
                        <input type="file" accept="image/*,.heic,.heif" multiple hidden data-reply-photos>` : ""}
                    <span class="lmx-discussion-composer-meta" id="${inputId}-count" data-reply-count></span>
                </span>
                <span data-draft-hint class="lmx-discussion-draft-hint">Kept while this page is open</span>
                <button class="lmx-discussion-quiet-action lmx-discussion-discard" type="button" data-reply-action="discard"
                    aria-label="Discard ${editing ? "reply edit" : "reply draft"}"
                    title="Discard ${editing ? "reply edit" : "reply draft"}"
                    ${editing ? "data-reply-edit-cancel" : "data-reply-cancel"}><i class="fas fa-trash-can" aria-hidden="true"></i><span>Discard</span></button>`}
                <button class="lmx-button" type="button" data-reply-action="submit"
                    title="${/Mac|iPhone|iPad/.test(navigator.platform) ? "⌘" : "Ctrl"}+Enter to ${editing ? "save" : "post"}"
                    aria-keyshortcuts="Control+Enter Meta+Enter"
                    ${editing ? "data-reply-edit-submit" : "data-reply-submit"} disabled>${editing ? "Save reply" : simpleAdvice ? "Post advice" : "Post reply"}</button>
            </div>
        </div>`;
        const composer = slot.querySelector<HTMLElement>("[data-discussion-draft]")!;
        const textarea = composer.querySelector<HTMLTextAreaElement>("textarea")!;
        composer.querySelector("[data-advice-retarget]")?.addEventListener("click", () => {
            const note = Array.from(discussionFeedNotes.values()).find(candidate => isDiscussionDraftThread(candidate, draft));
            const active = note?.advice?.activeAdviceReplyId;
            const thread = discussionDraftThread(draft, "notes");
            const target = Array.from(thread?.querySelectorAll<HTMLButtonElement>("[data-discussion-reply]") || [])
                .find(button => button.dataset.adviceRootId === active);
            if (!active || !target) return;
            const key = discussionDraftKey(target);
            if (discussionDrafts.has(key) && discussionDrafts.get(key) !== draft) {
                draft.error = "Another draft is already open under the active advice. Finish or discard it first.";
                updateDiscussionDraftControls();
                return;
            }
            closeDiscussionDraft();
            discussionDrafts.delete(draft.key);
            draft.key = key;
            draft.adviceRootId = active;
            draft.replyToId = null;
            draft.replyTo = null;
            draft.error = null;
            draft.submittedBody = null;
            draft.replyId = createDiscussionReplyId();
            discussionDrafts.set(key, draft);
            openDiscussionDraft(target, null);
        });
        if (editing) wireSavedPhotoButtons(composer, () => {
            draft.removedPhotoNames = removedPhotoNames(composer);
            updateDiscussionDraftControls();
        });
        if (photoPicker) wireDiscussionDraftPhotos(composer, draft);
        textarea.value = draft.body;
        textarea.setSelectionRange(draft.selectionStart, draft.selectionEnd);
        const rememberSelection = () => {
            draft.selectionStart = textarea.selectionStart;
            draft.selectionEnd = textarea.selectionEnd;
            persistDiscussionDrafts();
        };
        wireMentionAutocomplete(textarea, () => {
            if (discussionMutation === draft.key) return;
            const wasDirty = discussionDraftHasChanges(draft);
            const previousError = draft.error;
            const previousNotice = draft.notice;
            const storageFailed = discussionDraftStorageFailed;
            draft.body = textarea.value;
            draft.notice = null;
            draft.selectionStart = textarea.selectionStart;
            draft.selectionEnd = textarea.selectionEnd;
            if (draft.errorKind !== "auth" && draft.error && draft.body.trim() !== draft.submittedBody) { draft.error = null; draft.errorKind = null; }
            // Typing changes this composer, not every reply and history control in the feed.
            if (wasDirty !== discussionDraftHasChanges(draft) || previousError !== draft.error) {
                for (const surface of ["notes", "checkin"]) {
                    const thread = discussionDraftThread(draft, surface);
                    if (thread) updateDiscussionDraftControls(thread);
                }
            }
            else {
                persistDiscussionDrafts();
                if (previousNotice || storageFailed !== discussionDraftStorageFailed) updateDiscussionComposerControls(composer, draft);
                else updateDiscussionComposerInput(composer, draft);
            }
        });
        textarea.addEventListener("select", rememberSelection);
        textarea.addEventListener("blur", rememberSelection);
        composer.addEventListener("keydown", event => {
            if (event.key === "Escape" && !event.isComposing && !event.defaultPrevented) {
                event.preventDefault();
                event.stopPropagation();
                if (simpleAdvice) { closeDiscussionDraft(); returnFocus(); }
                else composer.querySelector<HTMLButtonElement>("[data-reply-action='close']")?.click();
            }
        });
        textarea.addEventListener("keydown", event => {
            if ((event.ctrlKey || event.metaKey) && event.key === "Enter" && !event.isComposing && !event.defaultPrevented) {
                event.preventDefault();
                composer.querySelector<HTMLButtonElement>("[data-reply-action='submit']:not(:disabled)")?.click();
            }
        });
        const returnFocus = () => {
            const replySource = Array.from(discussionDraftThread(draft, surface)?.querySelectorAll<HTMLElement>("[data-discussion-reply-id]") || [])
                .find(reply => reply.dataset.discussionReplyId === draft.returnReplyId)?.querySelector<HTMLButtonElement>("[data-discussion-reply-to]");
            const visibleReplySource = replySource?.getClientRects().length ? replySource : null;
            const quickSource = draft.returnToQuickReply || (replySource && !visibleReplySource)
                ? discussionDraftThread(draft, surface)?.querySelector<HTMLButtonElement>("[data-discussion-quick-reply]") : null;
            const source = (quickSource?.getClientRects().length ? quickSource : null) || visibleReplySource || (button.isConnected ? button : discussionDraftButton(draft, surface)) ||
                discussionDraftThread(draft, surface)?.querySelector<HTMLButtonElement>("[data-discussion-reply]");
            source?.focus({ preventScroll: true });
        };
        composer.querySelector("[data-reply-action='close']")?.addEventListener("click", () => {
            closeDiscussionDraft();
            returnFocus();
        });
        composer.querySelector("[data-reply-action='discard']")?.addEventListener("click", () => {
            if (discussionMutation === draft.key) return;
            const discarded = { ...draft };
            discardedDiscussionDrafts.set(draft.key, discarded);
            window.setTimeout(() => {
                if (discardedDiscussionDrafts.get(draft.key) !== discarded) return;
                discardedDiscussionDrafts.delete(draft.key);
                revokeDiscussionPhotoPreviews(discarded);
                renderDiscussionDiscardUndo();
            }, 15000);
            discussionDrafts.delete(draft.key);
            closeDiscussionDraft();
            returnFocus();
        });
        composer.querySelector("[data-reply-action='submit']")?.addEventListener("click", () => void submitDiscussionReply(draft));
    }

    function restoreActiveDiscussionDraft(root: ParentNode): void {
        ensureDiscussionEditDraftButtons(root);
        if (!activeDiscussionDraft || !participantState || !accessToken) return;
        const draft = discussionDrafts.get(activeDiscussionDraft.key);
        if (!draft || draft.participantId !== participantState.participant.id) return;
        if (Array.from(document.querySelectorAll<HTMLElement>("[data-discussion-draft]"))
            .some(composer => composer.dataset.discussionDraft === draft.key)) return;
        const button = discussionDraftButton(draft, activeDiscussionDraft.surface, root);
        if (button) mountDiscussionDraft(button, draft);
    }

    // Only restore focus when rendering replaced the control the person was using.
    function preserveDiscussionDraftFocus(root: HTMLElement): () => void {
        const focused = document.activeElement;
        if (!(focused instanceof HTMLElement) || !root.contains(focused)) return () => {};
        const composer = focused.closest<HTMLElement>("[data-discussion-draft]");
        if (!composer) return () => {};
        const key = composer.dataset.discussionDraft;
        const selector = focused instanceof HTMLTextAreaElement ? "textarea" : `[data-reply-action='${focused.dataset.replyAction}']`;
        const top = focused.getBoundingClientRect().top;
        return () => {
            const next = Array.from(root.querySelectorAll<HTMLElement>("[data-discussion-draft]"))
                .find(candidate => candidate.dataset.discussionDraft === key)?.querySelector<HTMLElement>(selector);
            if (!next || !next.getClientRects().length) return;
            next.focus({ preventScroll: true });
            const shift = next.getBoundingClientRect().top - top;
            const panel = next.closest<HTMLElement>(".lmx-checkin-dialog-panel");
            if (panel) panel.scrollTop += shift;
            else window.scrollBy({ top: shift, behavior: "instant" });
        };
    }

    function updateDiscussionDraftControls(root: Document | HTMLElement = document): void {
        const articles = root instanceof HTMLElement ? [root] : Array.from(root.querySelectorAll<HTMLElement>("article[data-discussion-post-participant-id]"));
        ensureDiscussionEditDraftButtons(root);
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply], [data-discussion-reply-edit]").forEach(button => {
            const key = discussionDraftKey(button);
            const draft = discussionDrafts.get(key);
            const dirty = !!draft && discussionDraftHasChanges(draft);
            const pending = discussionMutation === key;
            const editing = button.hasAttribute("data-discussion-reply-edit");
            const givingAdvice = !editing && button.dataset.isAdvice === "true";
            const container = (editing ? button.closest("[data-discussion-reply-id]") : null) || button.closest("article[data-discussion-post-participant-id]");
            const open = activeDiscussionDraft?.key === key && activeDiscussionDraft.surface === discussionDraftSurface(button) &&
                !!container?.querySelector("[data-discussion-draft]");
            if (givingAdvice) button.hidden = open;
            const label = pending ? (editing ? "Saving…" : "Posting…")
                : open ? (editing ? "Editing" : "Writing")
                : draft?.error ? (editing ? "Retry edit" : givingAdvice ? "Retry advice" : "Retry reply")
                : dirty ? (editing ? "Resume edit" : givingAdvice ? "Resume advice" : "Resume reply") : editing ? "Edit" : givingAdvice ? button.dataset.adviceLabel || "Give advice" : "Reply";
            if (editing) {
                button.textContent = label;
                button.disabled = discussionMutation === `delete:${button.closest<HTMLElement>("[data-discussion-reply-id]")?.dataset.discussionReplyId}`;
            }
            else if (button.querySelector("span")) button.querySelector("span")!.textContent = label;
            button.classList.toggle("has-draft", dirty || pending);
            button.setAttribute("aria-label", open ? (editing ? "Close reply edit" : `Close ${givingAdvice ? "advice" : "reply"} to ${button.dataset.postDisplayName || "participant"}`)
                : editing ? `${dirty ? "Resume" : "Edit"} reply${dirty ? " edit" : ""}`
                : `${label} to ${button.dataset.postDisplayName || "participant"}`);
            button.setAttribute("aria-expanded", String(open));
            if (!editing) {
                const quick = container?.querySelector<HTMLButtonElement>("[data-discussion-quick-reply]");
                if (quick) {
                    quick.hidden = open;
                    quick.classList.toggle("has-draft", dirty || pending);
                    quick.querySelector<HTMLElement>("[data-discussion-quick-label]")!.textContent = pending ? "Posting your reply…"
                        : draft?.error ? "Retry your reply…" : dirty ? "Resume your reply…" : "Write a reply…";
                    quick.setAttribute("aria-label", `${dirty || pending ? "Resume reply" : "Reply"} to ${button.dataset.postDisplayName || "participant"}`);
                    quick.setAttribute("aria-expanded", String(open));
                }
            }
        });
        articles.forEach(updateDiscussionHistoryControls);
        root.querySelectorAll<HTMLButtonElement>("[data-discussion-reply-delete]").forEach(button => {
            button.disabled = !!discussionMutation;
        });
        articles.forEach(article => {
            const key = discussionPermalink({ participantId: article.dataset.discussionPostParticipantId || "",
                challengeDay: Number(article.dataset.discussionPostChallengeDay), systemPostId: article.dataset.discussionSystemPostId || null });
            if (!unavailableDiscussionThreads.has(key)) return;
            article.querySelectorAll<HTMLButtonElement>("[data-discussion-reply], [data-discussion-quick-reply], [data-discussion-reply-to], [data-discussion-reply-edit], [data-discussion-reply-delete], [data-discussion-replies-page]")
                .forEach(button => { button.disabled = true; });
        });
        const activeDraft = activeDiscussionDraft && discussionDrafts.get(activeDiscussionDraft.key);
        if (activeDraft) refreshDiscussionDraftQuote(activeDraft);
        persistDiscussionDrafts();
        renderDiscussionDiscardUndo(articles);
        root.querySelectorAll<HTMLElement>("[data-discussion-draft]").forEach(composer => {
            const draft = discussionDrafts.get(composer.dataset.discussionDraft || "");
            if (draft) {
                updateDiscussionComposerContext(composer, draft);
                updateDiscussionComposerControls(composer, draft);
            }
        });
    }

    function updateDiscussionComposerInput(composer: HTMLElement, draft: DiscussionDraft): void {
        const textarea = composer.querySelector<HTMLTextAreaElement>("textarea")!;
        // Native sizing grows and shrinks without two synchronous layouts per letter.
        if (!supportsContentFieldSizing) {
            textarea.style.height = "auto";
            textarea.style.height = `${Math.min(textarea.scrollHeight + 2, parseFloat(getComputedStyle(textarea).maxHeight))}px`;
        }
        const count = composer.querySelector<HTMLElement>("[data-reply-count]")!;
        const length = draft.body.trim().length;
        const characterLimit = discussionCharacterLimit(draft.originalBody);
        const over = Math.max(0, length - characterLimit);
        textarea.dataset.characterLimit = String(characterLimit);
        updateControlText(count, over ? `${over} over` : `${length}/${characterLimit}`);
        count.title = characterAllowanceDescription(characterLimit);
        count.setAttribute("aria-label", over ? `${over} characters over the limit` : `${length} of ${characterLimit} characters`);
        count.classList.toggle("over-limit", over > 0);
        const mediaBlocked = hasBlockedReplyMedia(draft);
        updateControlText(composer.querySelector<HTMLElement>("[data-reply-media-hint]")!, mediaBlocked ? replyMediaHint : "");
        const invalid = String(over > 0 || mediaBlocked);
        if (textarea.getAttribute("aria-invalid") !== invalid) textarea.setAttribute("aria-invalid", invalid);
        count.classList.toggle("at-limit", length >= characterLimit);
        const submit = composer.querySelector<HTMLButtonElement>("[data-reply-action='submit']")!;
        const disabled = !!discussionMutation || !discussionDraftCanSubmit(draft, mediaBlocked);
        if (submit.disabled !== disabled) submit.disabled = disabled;
        const discard = composer.querySelector<HTMLButtonElement>("[data-reply-action='discard']");
        const cannotDiscard = discussionMutation === draft.key || !discussionDraftHasChanges(draft);
        if (discard && discard.disabled !== cannotDiscard) discard.disabled = cannotDiscard;
    }

    function updateDiscussionComposerControls(composer: HTMLElement, draft: DiscussionDraft): void {
        updateDiscussionComposerInput(composer, draft);
        const advice = Array.from(discussionFeedNotes.values()).find(note => isDiscussionDraftThread(note, draft))?.advice;
        const archived = discussionDraftArchived(draft, advice);
        const adviceBlocked = !!draft.isAdvice && !canGiveDiscussionAdvice(advice, draft.postParticipantId);
        const retarget = composer.querySelector<HTMLButtonElement>("[data-advice-retarget]");
        if (retarget) retarget.hidden = !archived || !advice?.activeAdviceReplyId || !!draft.editReplyId;
        const pending = discussionMutation === draft.key;
        const textarea = composer.querySelector<HTMLTextAreaElement>("textarea")!;
        if (textarea.readOnly !== pending) textarea.readOnly = pending;
        if (pending) {
            composer.querySelector<HTMLElement>(".lmx-mention-options")!.hidden = true;
            textarea.setAttribute("aria-expanded", "false");
            textarea.removeAttribute("aria-activedescendant");
        }
        const hint = composer.querySelector<HTMLElement>("[data-draft-hint]");
        if (hint) hint.textContent = pending ? (draft.editReplyId ? "Saving your edit…" : "Posting your reply…")
            : draft.photos?.length ? "Photos kept while this page is open" : discussionDraftStorageFailed ? "" : "Draft saved in this tab";
        const submit = composer.querySelector<HTMLButtonElement>("[data-reply-action='submit']")!;
        updateControlText(submit, pending ? (draft.editReplyId ? "Saving…" : "Posting…")
            : draft.errorKind === "auth" ? "Sign in" : draft.error ? "Retry" : draft.editReplyId ? "Save reply" : draft.isAdvice ? "Post advice" : "Post reply");
        updateButtonBusy(submit, pending);
        const kept = keptReplyPhotos(draft).length;
        const full = kept + (draft.photos?.length || 0) >= MAX_NOTE_PHOTOS;
        const picker = composer.querySelector<HTMLButtonElement>("[data-reply-photo-button]");
        if (picker) {
            const locked = replyMediaLocked(draft);
            picker.title = locked ? replyMediaHint : "Add photos (or paste or drop an image)";
            picker.setAttribute("aria-label", locked ? replyMediaHint : "Add photos");
            picker.querySelector("i")!.className = locked ? "fas fa-lock" : "fas fa-image";
            composer.querySelector<HTMLInputElement>("[data-reply-photos]")!.disabled = locked || pending || full;
        }
        composer.querySelectorAll<HTMLButtonElement>("[data-remove-reply-photo], [data-toggle-photo]").forEach(control => { control.disabled = pending; });
        composer.querySelectorAll<HTMLButtonElement>("[data-reply-photo-button], [data-removed] [data-toggle-photo]")
            .forEach(control => { control.disabled = pending || full; });
        const status = composer.querySelector<HTMLElement>(".lmx-status")!;
        status.textContent = archived ? "This conversation is now archived. Your draft is kept. Review it before moving to the active conversation."
            : adviceBlocked ? "Only someone ranked above the current adviser can give better advice. Your draft is kept."
            : draft.needsPhotos ? "Photos weren’t kept after reload. Add them again to continue."
            : draft.editReplyId && draft.removedPhotoNames?.length && !draft.body.trim() && !kept && !draft.photos?.length
                ? "Keep a photo or write a reply before saving."
            : draft.error ? `Couldn’t confirm your ${draft.editReplyId ? "edit" : "reply"}. ${draft.error}`
            : discussionMutation && !pending ? "Finishing another reply. You can keep writing."
            : draft.notice || (discussionDraftStorageFailed ? "Draft couldn’t be saved in this tab. Keep this page open." : "");
        status.classList.toggle("error", !!draft.error || discussionDraftStorageFailed);
    }

    async function deleteDiscussionReply(button: HTMLButtonElement): Promise<void> {
        if (!accessToken || !participantState || discussionMutation) return;
        const item = button.closest<HTMLElement>(".lmx-discussion-reply-item");
        const thread = item?.closest<HTMLElement>("article[data-discussion-post-participant-id][data-discussion-post-challenge-day]");
        const replyId = String(item?.dataset.discussionReplyId || "");
        const reply = findDiscussionReply(replyId);
        if (!item || !thread || !reply || reply.participantId !== participantState.participant.id) return;
        if (!window.confirm("Delete this reply?")) return;

        const currentAccessToken = accessToken;
        discussionMutation = `delete:${replyId}`;
        updateDiscussionDraftControls();
        const payload: DiscussionReplyDeletePayload = { accessToken, replyId };
        const status = item.querySelector<HTMLElement>(".lmx-discussion-reply-status");
        const original = button.textContent || "Delete";
        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        button.textContent = "Deleting...";
        try {
            const result = await postJson(`${API}/discussion/replies/delete`, payload);
            if (accessToken !== currentAccessToken || participantState?.participant.id !== reply.participantId) return;
            if (result.participant.id !== reply.participantId || result.deletedReplyId !== replyId) {
                throw new Error("Couldn’t confirm the deletion. Refresh to check the discussion.");
            }
            reconcileDiscussionReplyReference(replyId, null);
            const postKey = discussionPermalink({ participantId: String(thread.dataset.discussionPostParticipantId || ""),
                challengeDay: Number(thread.dataset.discussionPostChallengeDay), systemPostId: thread.dataset.discussionSystemPostId || null });
            const cachedThreads = new Set([...discussionFeedNotes.values(), ...discussionFeedUpdates.values(),
                ...(linkedDiscussionThread ? [linkedDiscussionThread] : [])]);
            for (const note of cachedThreads) {
                if (discussionPermalink(note) !== postKey) continue;
                const previousCount = reportedDiscussionReplyCount(note);
                note.replies = (note.replies || []).filter(candidate => candidate.id !== replyId);
                note.replyCount = Math.max(0, previousCount - 1);
                note.lastActivityAtUtc = note.replies.reduce((latest, candidate) =>
                    Date.parse(candidate.createdAtUtc) > Date.parse(latest) ? candidate.createdAtUtc : latest, note.updatedAtUtc);
            }
            for (const [key, draft] of discussionDrafts) {
                if (draft.editReplyId !== replyId) continue;
                discussionDrafts.delete(key);
                if (activeDiscussionDraft?.key === key) activeDiscussionDraft = null;
            }
            const cacheKey = discussionThreadKey(
                String(thread.dataset.discussionPostParticipantId || ""),
                Number(thread.dataset.discussionPostChallengeDay), thread.dataset.discussionSystemPostId);
            discussionReplyCache.delete(cacheKey);
            acceptParticipantState(result);
            renderParticipantDiscussion(result);
        } catch (err) {
            if (status) {
                status.textContent = messageOf(err);
                status.classList.add("error");
            }
            button.disabled = false;
            button.removeAttribute("aria-busy");
            button.textContent = original;
        } finally {
            if (discussionMutation === `delete:${replyId}`) discussionMutation = null;
            updateDiscussionDraftControls();
        }
    }

    function findDiscussionReply(replyId: string): DiscussionReply | null {
        if (!replyId) return null;
        for (const cache of discussionReplyCache.values()) {
            const cached = cache.byId.get(replyId);
            if (cached) return cached;
        }
        const collections = [
            Array.from(discussionFeedNotes.values()),
            participantState?.notes,
            participantState?.public?.notes,
            publicState?.notes,
            systemDiscussionThreads(participantState?.public),
            systemDiscussionThreads(publicState),
            linkedDiscussionThread ? [linkedDiscussionThread] : []
        ];
        for (const collection of collections) {
            for (const note of collection || []) {
                const reply = (note.replies || []).find(candidate => candidate.id === replyId);
                if (reply) return reply;
                const adviceReply = note.advice?.replies.find(candidate => candidate.id === replyId);
                if (adviceReply) return adviceReply;
            }
        }
        return null;
    }

    function replaceDiscussionReplyEverywhere(updated: DiscussionReply): void {
        reconcileDiscussionReplyReference(updated.id, updated);
    }

    function reconcileDiscussionReplyReference(replyId: string, updated: DiscussionReply | null): void {
        const context = updated ? { displayName: updated.displayName, body: updated.body } : null;
        const reconcile = (reply: DiscussionReply): DiscussionReply => updated && reply.id === replyId ? updated
            : reply.replyToId === replyId ? { ...reply, replyTo: context } : reply;
        discussionReplyCache.forEach(cache => {
            cache.byId.forEach((reply, id) => cache.byId.set(id, reconcile(reply)));
        });
        const collections = [
            Array.from(discussionFeedNotes.values()),
            Array.from(discussionFeedUpdates.values()),
            participantState?.notes,
            participantState?.public?.notes,
            publicState?.notes,
            systemDiscussionThreads(participantState?.public),
            systemDiscussionThreads(publicState),
            linkedDiscussionThread ? [linkedDiscussionThread] : []
        ];
        collections.forEach(collection => (collection || []).forEach(note => {
            if (note.advice) note.advice.replies = note.advice.replies.map(reconcile);
            if (!Array.isArray(note.replies)) return;
            note.replies = note.replies.map(reconcile);
        }));
        const systemPostCollections = [
            participantState?.public?.systemDiscussionPosts,
            publicState?.systemDiscussionPosts
        ];
        systemPostCollections.forEach(collection => (collection || []).forEach(post => {
            if (!Array.isArray(post.replies)) return;
            post.replies = post.replies.map(reconcile);
        }));
        discussionDrafts.forEach(draft => {
            if (draft.replyToId === replyId) draft.replyTo = context;
        });
        for (const [key, note] of discussionFeedUpdates) {
            if (JSON.stringify(note) !== JSON.stringify(discussionFeedNotes.get(key))) continue;
            discussionFeedUpdates.delete(key);
            discussionFeedPending.delete(key);
        }
    }

    async function submitDiscussionReply(draft: DiscussionDraft): Promise<void> {
        if (!accessToken || !participantState || discussionMutation ||
            draft.participantId !== participantState.participant.id || discussionDrafts.get(draft.key) !== draft) return;
        const body = draft.body.trim();
        if (!discussionDraftCanSubmit(draft)) return;
        if (draft.errorKind === "auth") { beginDiscussionSignInRecovery(draft); return; }
        if (draft.recoveringAdvicePhotos && (draft.submittedBody !== body ||
            (draft.submittedReplyToId || null) !== (draft.replyToId || null))) {
            draft.error = "Keep the original text and photos to check your last save, or discard this draft.";
            updateDiscussionDraftControls();
            return;
        }
        if (draft.submittedBody !== null && (draft.submittedBody !== body ||
            (draft.submittedReplyToId || null) !== (draft.replyToId || null))) draft.replyId = createDiscussionReplyId();
        draft.submittedBody = body;
        draft.submittedReplyToId = draft.replyToId || null;
        draft.error = null;
        discussionMutation = draft.key;
        const currentAccessToken = accessToken;
        const composer = document.activeElement?.closest<HTMLElement>("[data-discussion-draft]");
        if (composer?.dataset.discussionDraft === draft.key)
            composer.querySelector<HTMLTextAreaElement>("textarea")?.focus({ preventScroll: true });
        updateDiscussionDraftControls();
        let completionInterrupted = false;
        const completionListeners = new AbortController();
        for (const event of ["wheel", "touchmove", "pointerdown", "keydown"])
            document.addEventListener(event, () => { completionInterrupted = true; },
                { capture: true, passive: true, signal: completionListeners.signal });
        try {
            if (draft.editReplyId) {
                const payload: DiscussionReplyEditPayload = { accessToken, replyId: draft.editReplyId, body, originalBody: draft.originalBody,
                    ...(draft.removedPhotoNames?.length ? { removedPhotoNames: draft.removedPhotoNames } : {}) };
                let updated: DiscussionReply;
                if (draft.photos?.length) {
                    const form = await discussionEditFormData(payload, draft.photos, draft.photoUploads ??= []);
                    persistDiscussionDrafts();
                    updated = await postForm(`${API}/discussion/replies/edit`, form);
                } else updated = await postJson(`${API}/discussion/replies/edit`, payload);
                if (accessToken !== currentAccessToken || participantState?.participant.id !== draft.participantId) return;
                if (updated.id !== draft.editReplyId || updated.participantId !== draft.participantId || updated.isDeleted ||
                    !confirmsDiscussionCaption(draft.originalBody, body, updated.body) ||
                    !confirmsDiscussionPhotos(updated.images, keptReplyPhotos(draft).length + (draft.photos?.length || 0), draft.removedPhotoNames)) {
                    throw invalidApiResponse(`${API}/discussion/replies/edit`);
                }
                replaceDiscussionReplyEverywhere(updated);
                stateAcceptanceGeneration++;
                // This edit is already in the feed, which may be newer than the last full state.
                discussionFeedAcceptedGeneration = stateAcceptanceGeneration;
            } else {
                const payload: DiscussionReplyPayload = {
                    accessToken, postParticipantId: draft.postParticipantId, challengeDay: draft.challengeDay,
                    systemPostId: draft.systemPostId, body, replyId: draft.replyId, replyToId: draft.replyToId || null,
                    isAdvice: !!draft.isAdvice, adviceRootId: draft.adviceRootId || null
                };
                const result = await postDiscussionDraft(draft, payload);
                if (accessToken !== currentAccessToken || participantState?.participant.id !== draft.participantId) return;
                if (result.participant.id !== draft.participantId || result.savedReplyId !== payload.replyId) {
                    throw invalidApiResponse(`${API}/discussion/replies`);
                }
                acceptParticipantState(result);
            }
            const focused = document.activeElement;
            const restoreFocus = !completionInterrupted && focused instanceof HTMLElement &&
                focused.closest<HTMLElement>("[data-discussion-draft]")?.dataset.discussionDraft === draft.key;
            const surface = activeDiscussionDraft?.key === draft.key ? activeDiscussionDraft.surface : "notes";
            const restoreOtherDraftFocus = preserveDiscussionDraftFocus(document.body);
            discussionMutation = null;
            renderParticipantDiscussion(participantState);
            revokeDiscussionPhotoPreviews(draft);
            discussionDrafts.delete(draft.key);
            if (activeDiscussionDraft?.key === draft.key) closeDiscussionDraft();
            for (const name of ["notes", "checkin"]) {
                const thread = discussionDraftThread(draft, name);
                const button = discussionDraftButton(draft, name) || thread?.querySelector<HTMLButtonElement>("[data-discussion-reply]");
                const slot = (draft.editReplyId ? button?.closest("[data-discussion-reply-id]") : null) || thread;
                if (!slot) continue;
                if (draft.editReplyId) {
                    const feedback = document.createElement("div");
                    feedback.className = "lmx-discussion-feedback";
                    feedback.setAttribute("role", "status");
                    feedback.textContent = "Reply saved.";
                    slot.append(feedback);
                }
                if (restoreFocus && name === surface) {
                    const accepted = Array.from(thread?.querySelectorAll<HTMLElement>("[data-discussion-reply-id]") || [])
                        .find(item => item.dataset.discussionReplyId === (draft.editReplyId || draft.replyId));
                    if (thread && accepted) {
                        if (thread.dataset.feedKey) discussionReplyVisibility.set(thread.dataset.feedKey, true);
                        updateDiscussionFold(thread);
                        accepted.hidden = false;
                        accepted.classList.add("lmx-discussion-just-saved");
                        if (draft.editReplyId) button?.focus({ preventScroll: true });
                        else accepted.focus({ preventScroll: true });
                        accepted.scrollIntoView({ block: "nearest", behavior: "instant" });
                        window.setTimeout(() => accepted.classList.remove("lmx-discussion-just-saved"), 1800);
                    } else button?.focus({ preventScroll: true });
                }
            }
            restoreOtherDraftFocus();
        } catch (err) {
            if (accessToken === currentAccessToken && participantState?.participant.id === draft.participantId) {
                const replyChanged = hasProperties(err, "status") && err.status === 409 && hasStringProperty(err, "currentBody");
                if (draft.editReplyId && replyChanged) {
                    const reply = findDiscussionReply(draft.editReplyId);
                    if (reply && textareaText(reply.body) === draft.originalBody) replaceDiscussionReplyEverywhere({ ...reply, body: err.currentBody });
                    if (participantState) renderParticipantDiscussion(participantState);
                } else if (hasProperties(err, "status") && err.status === 409) {
                    try { await refreshDiscussionState(); } catch { /* Preserve the draft even if recovery is offline. */ }
                }
                draft.errorKind = isAuthFailure(err) ? "auth" : replyChanged || err instanceof PhotoPreparationError || (hasProperties(err, "status") && err.status === 400) ? "validation" : "network";
                draft.error = draft.errorKind === "auth" ? "Sign in again to continue. Your draft is kept."
                    : draft.errorKind === "validation" ? messageOf(err)
                    : navigator.onLine === false ? "You’re offline. Your draft is kept; retry when connected."
                    : "Your draft is kept. Retry to check whether it was saved.";
            }
        } finally {
            completionListeners.abort();
            const restoreDraftFocus = preserveDiscussionDraftFocus(document.body);
            if (discussionMutation === draft.key) discussionMutation = null;
            updateDiscussionDraftControls();
            restoreDraftFocus();
        }
    }

    function createDiscussionReplyId(): string {
        return window.crypto.randomUUID().replace(/-/g, "");
    }

    function renderParticipantDiscussion(state: ParticipantState): void {
        renderNotes(participantDiscussionThreads(state), true);
    }

    function leaderboardRank(state: PublicState, row: LeaderboardRow): number {
        // Keep cached/older API responses consistent with the server's competition ranks.
        return row.rank && row.rank > 0 ? row.rank
            : 1 + (state.leaderboard || []).filter(other => other.totalPoints > row.totalPoints).length;
    }

    function participantNameHtml(row: LeaderboardRow, nameHtml: string, rank: number): string {
        const avatar = participantAvatarDetails(row, row.displayName);
        const avatarClass = avatar.hasProfileImage ? "lmx-participant-avatar" : "lmx-participant-avatar placeholder";
        const hydrationAttributes = participantAvatarHydrationAttributes("participant", row.participantId, row.displayName, avatar.hasProfileImage);
        const badges = [row.challengeInactive ? "Resting" : ""].filter(Boolean);
        const rankNumber = Number.isFinite(Number(rank)) ? Math.trunc(Number(rank)) : null;
        const rankHtml = rankNumber && rankNumber > 0
            ? `<span class="lmx-rank${rankNumber <= 3 ? " lmx-rank--podium" : ""}" aria-label="Rank ${rankNumber}">#${rankNumber}</span>`
            : `<span class="lmx-rank-slot" aria-hidden="true"></span>`;
        return `<div class="lmx-participant-name">
            ${rankHtml}
            <span class="${avatarClass}" ${hydrationAttributes} aria-hidden="${avatar.hasProfileImage ? "false" : "true"}">
                <img src="${escAttr(avatar.image)}" alt="${escAttr(avatar.alt)}" loading="lazy" decoding="async">
            </span>
            <span class="lmx-participant-label">${nameHtml}${badges.length ? `<span class="lmx-row-badges">${badges.map(badge => `<em>${esc(badge)}</em>`).join("")}</span>` : ""}</span>
        </div>`;
    }

    function participantAvatarDetails(
        row: LeaderboardRow | null,
        displayName: string
    ): { image: string; hasProfileImage: boolean; alt: string } {
        const athlete = row ? findAthleteForParticipant(row) : null;
        const profileImage = String(row?.profileImageUrl || "").trim();
        const athleteProfileImage = isPlaceholderProfileImage(athlete?.profilePic) ? "" : (athlete?.profilePic || "");
        const image = athleteProfileImage || profileImage || ATHLETE_PLACEHOLDER_IMAGE;
        const hasProfileImage = !!(athleteProfileImage || profileImage);
        return {
            image,
            hasProfileImage,
            alt: hasProfileImage ? `${displayName || "Participant"} profile picture` : ""
        };
    }

    function participantAvatarHydrationAttributes(
        kind: "participant" | "discussion" | "mention",
        participantId: string,
        displayName: string,
        hasProfileImage: boolean
    ): string {
        return `data-lmx-participant-avatar="${escAttr(kind)}" data-participant-id="${escAttr(participantId)}" data-display-name="${escAttr(displayName)}" data-lwc-image-role="${hasProfileImage ? "athlete" : "illustration"}"`;
    }

    function hydrateRenderedParticipantAvatars(): void {
        restingBoardRows = null;
        const participants = new Map(challengeParticipants().map(row => [row.participantId, row]));
        document.querySelectorAll<HTMLElement>("[data-lmx-participant-avatar]").forEach(container => {
            const row = participants.get(String(container.dataset.participantId || ""));
            if (!row) return;

            const displayName = String(container.dataset.displayName || row.displayName || "Participant");
            const avatar = participantAvatarDetails(row, displayName);
            container.dataset.lwcImageRole = avatar.hasProfileImage ? "athlete" : "illustration";
            if (container.dataset.lmxParticipantAvatar === "mention") {
                container.className = avatar.hasProfileImage ? "lmx-mention-avatar" : "lmx-mention-avatar fallback";
                container.setAttribute("aria-hidden", "true");
                if (avatar.hasProfileImage) replaceAvatarContents(container, avatar.image, "");
                else container.textContent = displayName.slice(0, 1).toLocaleUpperCase();
                return;
            }

            const baseClass = container.dataset.lmxParticipantAvatar === "discussion"
                ? "lmx-discussion-author-avatar"
                : "lmx-participant-avatar";
            container.className = avatar.hasProfileImage ? baseClass : `${baseClass} placeholder`;
            container.setAttribute("aria-hidden", avatar.hasProfileImage ? "false" : "true");
            if (!avatar.hasProfileImage && container.dataset.lmxParticipantAvatar === "discussion") container.replaceChildren();
            else replaceAvatarContents(container, avatar.image, avatar.alt);
        });
    }

    function replaceAvatarContents(container: HTMLElement, source: string, alt: string): void {
        const current = container.firstElementChild;
        if (container.childElementCount === 1 && current instanceof HTMLImageElement
            && current.getAttribute("src") === source) {
            if (current.alt !== alt) current.alt = alt;
            return;
        }
        const image = document.createElement("img");
        image.setAttribute("src", source);
        image.setAttribute("alt", alt);
        image.loading = "lazy";
        image.decoding = "async";
        container.replaceChildren(image);
    }

    function isPlaceholderProfileImage(url: unknown): boolean {
        const value = String(url || "").trim();
        // Recognize both generations independently of the current asset version.
        return !value || /\/assets\/content-images\/(?:play-athlete-placeholder|headshot)\.(?:webp|jpg)(?:[?#]|$)/.test(value);
    }

    function findAthleteForParticipant(row: LeaderboardRow): AthleteOption | null {
        if (!row || !row.athleteUrl || !athleteDirectory.length) return null;
        const slug = normalizeAthleteSlug(row.athleteUrl);
        if (!slug) return null;
        return athleteDirectory.find(athlete => normalizeAthleteSlug(athlete.slug) === slug) || null;
    }

    function isAthleteRecord(value: unknown): value is AthleteRecord {
        return typeof value === "object" && value !== null && !Array.isArray(value);
    }

    function loadAthleteDirectory(): Promise<AthleteOption[]> {
        if (athleteDirectoryPromise) return athleteDirectoryPromise;

        athleteDirectoryState = "loading";
        athleteSelectors.forEach(selector => selector.refreshDirectory());
        athleteDirectoryPromise = requestJson("/api/data/athletes", { headers: { "Accept": "application/json" } })
            .finally(() => window.LwcTouch?.waitForPress?.())
            .then(data => {
                if (!Array.isArray(data)) throw new Error("Invalid athlete directory");
                return data;
            })
            .then(data => {
                const athletes = Array.isArray(data) ? data.filter(isAthleteRecord) : [];
                quoteAthleteResults = buildQuoteAthleteResults(athletes);
                athleteDirectory = athletes
                    .map(a => ({
                        name: String(a.DisplayName || a.Name || "").trim(),
                        legalName: String(a.Name || "").trim(),
                        slug: String(a.AthleteSlug || "").trim(),
                        profilePic: String(a.ProfilePicLeaderboardThumb || a.ProfilePicThumb || a.ProfilePic || "").trim()
                    }))
                    .filter(a => a.name && a.slug)
                    .sort((a, b) => a.name.localeCompare(b.name));

                athleteDirectoryState = "ready";
                hydrateRenderedParticipantAvatars();
                return athleteDirectory;
            })
            .catch(() => {
                athleteDirectoryState = "error";
                athleteDirectoryPromise = null;
                return [];
            })
            .finally(() => athleteSelectors.forEach(selector => selector.refreshDirectory()));

        return athleteDirectoryPromise;
    }

    function buildQuoteAthleteResults(athletes: AthleteRecord[]): QuoteAthlete[] {
        const rows = (Array.isArray(athletes) ? athletes : [])
            .map(buildQuoteAthleteRankRow)
            .filter((athlete): athlete is QuoteAthlete => athlete !== null)
            .sort(compareQuoteAthleteRank);

        rows.forEach((athlete, index) => {
            athlete.rank = index + 1;
        });
        assignQuoteBestRankCandidates(rows);
        return rows;
    }

    function buildQuoteAthleteRankRow(athlete: AthleteRecord): QuoteAthlete | null {
        const slug = String(athlete?.AthleteSlug || "").trim();
        const name = String(athlete?.DisplayName || athlete?.Name || "").trim();
        const legalName = String(athlete?.Name || "").trim();
        const dob = parseQuoteDateOfBirth(athlete?.DateOfBirth);
        if (!slug || !name || !dob) return null;

        const now = new Date();
        const chronologicalAge = calculateQuoteAgeAtDate(dob, now);
        const phenoStats = calculateQuotePhenoStats(athlete, dob, chronologicalAge);
        const bortzStats = calculateQuoteBortzStats(athlete, dob);
        const crowdAge = toFiniteNumber(athlete.CrowdAge);
        const crowdCount = Math.max(0, Math.trunc(toFiniteNumber(athlete.CrowdCount) || 0));
        const crowdAgeReduction = crowdAge !== null && Number.isFinite(chronologicalAge)
            ? crowdAge - chronologicalAge
            : null;
        const generationApi = readSharedWindowApi();
        const generation = typeof generationApi.getGeneration === "function"
            ? generationApi.getGeneration.call(window, dob.getFullYear())
            : resolveQuoteGeneration(dob.getFullYear());

        return {
            name,
            legalName,
            slug,
            profilePic: String(athlete.ProfilePic || athlete.ProfilePicLeaderboardThumb || athlete.ProfilePicThumb || "").trim(),
            dateOfBirth: dob,
            chronologicalAge,
            crowdAge,
            crowdCount,
            crowdAgeReduction,
            lowestBortzAge: bortzStats.lowestBortzAge,
            chronoAtLowestBortzAge: bortzStats.chronoAtLowestBortzAge,
            bortzAgeReduction: bortzStats.bortzAgeReduction,
            bortzAgeImprovement: Number.isFinite(athlete.BortzAgeImprovementFromWorst)
                ? Number(athlete.BortzAgeImprovementFromWorst)
                : bortzStats.bortzAgeImprovement,
            lowestPhenoAge: phenoStats.lowestPhenoAge,
            chronoAtLowestPhenoAge: phenoStats.chronoAtLowestPhenoAge,
            ageReduction: phenoStats.ageReduction,
            ageReductionPercent: phenoStats.ageReductionPercent,
            phenoAgeImprovement: Number.isFinite(athlete.PhenoAgeImprovementFromWorst)
                ? Number(athlete.PhenoAgeImprovementFromWorst)
                : phenoStats.phenoAgeImprovement,
            division: String(athlete.Division || "").trim(),
            generation,
            exclusiveLeague: String(athlete.ExclusiveLeague || "").trim(),
            bestRankCandidates: []
        };
    }

    function calculateQuotePhenoStats(athlete: AthleteRecord, dob: Date, chronologicalAge: number): QuotePhenoStats {
        let lowestPhenoAge = Infinity;
        let bestAgeReduction = Infinity;
        let chronoAtLowestPhenoAge = chronologicalAge;
        const phenoAgeApi = readSharedWindowApi().PhenoAge;
        const phenoSubmissionAges = quoteBiomarkers(athlete)
            .filter(isQuoteCompleteBiomarkerSet)
            .map((entry, index) => {
                const submittedAt = parseQuoteDate(entry.Date) || new Date();
                const ageAtEntry = calculateQuoteAgeAtDate(dob, submittedAt);
                const values = [
                    ageAtEntry,
                    entry.AlbGL,
                    entry.CreatUmolL,
                    entry.GluMmolL,
                    Math.log(entry.CrpMgL / 10),
                    entry.Wbc1000cellsuL,
                    entry.LymPc,
                    entry.McvFL,
                    entry.RdwPc,
                    entry.AlpUL
                ];
                const phenoAge = phenoAgeApi && typeof phenoAgeApi.calculatePhenoAge === "function"
                    ? phenoAgeApi.calculatePhenoAge(values)
                    : NaN;
                if (Number.isFinite(phenoAge)) bestAgeReduction = Math.min(bestAgeReduction, phenoAge - ageAtEntry);
                if (Number.isFinite(phenoAge) && phenoAge < lowestPhenoAge) {
                    lowestPhenoAge = phenoAge;
                    chronoAtLowestPhenoAge = ageAtEntry;
                }
                return { submittedAt, index, phenoAge };
            })
            .filter(result => Number.isFinite(result.phenoAge));

        if (!Number.isFinite(lowestPhenoAge)) {
            lowestPhenoAge = chronologicalAge;
            chronoAtLowestPhenoAge = chronologicalAge;
        }

        const ageReduction = Number.isFinite(bestAgeReduction) ? bestAgeReduction
            : Number.isFinite(chronologicalAge) ? 0 : null;
        const ageReductionPercent = Number.isFinite(lowestPhenoAge) && Number.isFinite(chronoAtLowestPhenoAge) && chronoAtLowestPhenoAge > 0
            ? (1 - lowestPhenoAge / chronoAtLowestPhenoAge) * 100
            : null;
        let phenoAgeImprovement = null;
        if (phenoSubmissionAges.length >= 2) {
            const latest = phenoSubmissionAges.slice().sort(compareQuoteSubmissionDate).at(-1);
            const worst = Math.max(...phenoSubmissionAges.map(result => result.phenoAge));
            if (latest) phenoAgeImprovement = latest.phenoAge - worst;
        }

        return {
            lowestPhenoAge,
            chronoAtLowestPhenoAge,
            ageReduction,
            ageReductionPercent,
            phenoAgeImprovement
        };
    }

    function calculateQuoteBortzStats(athlete: AthleteRecord, dob: Date): QuoteBortzStats {
        let lowestBortzAge = null;
        let chronoAtLowestBortzAge = null;
        let bortzAgeReduction = null;
        let bortzAgeImprovement = null;
        let bortzMin = Infinity;
        let bestAgeReduction = Infinity;
        const bortzAgeApi = readSharedWindowApi().BortzAge;

        const bortzSubmissionAges = quoteBiomarkers(athlete)
            .filter(isQuoteCompleteBortzBiomarkerSet)
            .map((entry, index) => {
                const submittedAt = parseQuoteDate(entry.Date) || new Date();
                const ageAtEntry = calculateQuoteAgeAtDate(dob, submittedAt);
                const values = buildQuoteBortzValues(entry, ageAtEntry);
                const bortzAge = bortzAgeApi && typeof bortzAgeApi.calculateBortzAge === "function"
                    ? bortzAgeApi.calculateBortzAge(ageAtEntry, values)
                    : NaN;
                if (Number.isFinite(bortzAge)) bestAgeReduction = Math.min(bestAgeReduction, bortzAge - ageAtEntry);
                if (Number.isFinite(bortzAge) && bortzAge < bortzMin) {
                    bortzMin = bortzAge;
                    chronoAtLowestBortzAge = ageAtEntry;
                }
                return { submittedAt, index, bortzAge };
            })
            .filter(result => Number.isFinite(result.bortzAge));

        if (Number.isFinite(bortzMin) && chronoAtLowestBortzAge !== null) {
            lowestBortzAge = bortzMin;
            bortzAgeReduction = bestAgeReduction;
        }

        if (bortzSubmissionAges.length >= 2) {
            const latest = bortzSubmissionAges.slice().sort(compareQuoteSubmissionDate).at(-1);
            const worst = Math.max(...bortzSubmissionAges.map(result => result.bortzAge));
            if (latest) bortzAgeImprovement = latest.bortzAge - worst;
        }

        return {
            lowestBortzAge,
            chronoAtLowestBortzAge,
            bortzAgeReduction,
            bortzAgeImprovement
        };
    }

    function quoteBiomarkers(athlete: AthleteRecord): BiomarkerEntry[] {
        return Array.isArray(athlete?.Biomarkers) ? athlete.Biomarkers : [];
    }

    function isQuoteCompleteBiomarkerSet(entry: BiomarkerEntry): entry is CompletePhenoBiomarkerEntry {
        const values = [
            entry?.Wbc1000cellsuL,
            entry?.LymPc,
            entry?.McvFL,
            entry?.RdwPc,
            entry?.AlbGL,
            entry?.AlpUL,
            entry?.CreatUmolL,
            entry?.GluMmolL,
            entry?.CrpMgL
        ];
        return values.every(Number.isFinite) && Number(entry.CrpMgL) > 0;
    }

    function isQuoteCompleteBortzBiomarkerSet(entry: BiomarkerEntry): entry is CompleteBortzBiomarkerEntry {
        if (!entry || !entry.Date) return false;
        const values = [
            entry.AlbGL,
            entry.AlpUL,
            entry.UreaMmolL,
            entry.CholesterolMmolL,
            entry.CreatUmolL,
            entry.CystatinCMgL,
            entry.Hba1cMmolMol,
            entry.CrpMgL,
            entry.GgtUL,
            entry.Rbc10e12L,
            entry.McvFL,
            entry.RdwPc,
            entry.Wbc1000cellsuL,
            entry.MonocytePc,
            entry.NeutrophilPc,
            entry.LymPc,
            entry.AltUL,
            entry.ShbgNmolL,
            entry.VitaminDNmolL,
            entry.GluMmolL,
            entry.MchPg,
            entry.ApoA1GL
        ];
        return values.every(Number.isFinite) &&
            Number(entry.CrpMgL) > 0 &&
            Number(entry.GgtUL) > 0 &&
            Number(entry.AltUL) > 0 &&
            Number(entry.ShbgNmolL) > 0 &&
            Number(entry.VitaminDNmolL) > 0;
    }

    function buildQuoteBortzValues(entry: CompleteBortzBiomarkerEntry, ageAtEntry: number): number[] {
        const wbc = Number(entry.Wbc1000cellsuL);
        const monocyteCount = wbc * Number(entry.MonocytePc) / 100;
        const neutrophilCount = wbc * Number(entry.NeutrophilPc) / 100;
        return [
            ageAtEntry,
            entry.AlbGL,
            entry.AlpUL,
            entry.UreaMmolL,
            entry.CholesterolMmolL,
            entry.CreatUmolL,
            entry.CystatinCMgL,
            entry.Hba1cMmolMol,
            entry.CrpMgL,
            entry.GgtUL,
            entry.Rbc10e12L,
            entry.McvFL,
            entry.RdwPc,
            monocyteCount,
            neutrophilCount,
            entry.LymPc,
            entry.AltUL,
            entry.ShbgNmolL,
            entry.VitaminDNmolL,
            entry.GluMmolL,
            entry.MchPg,
            entry.ApoA1GL
        ];
    }

    function buildQuoteViewHref(view: string): string {
        return `/league/${encodeURIComponent(String(view || "").trim())}`;
    }

    function buildQuoteFiltersHref(filters: string | string[]): string {
        const values = (Array.isArray(filters) ? filters : [filters])
            .map(value => String(value || "").trim())
            .filter(Boolean)
            .map(value => quoteSlugifyName(value, true));
        return values.length ? `/league/${values.join("/")}` : "/leaderboard";
    }

    function quoteSlugifyName(name: string, encode: boolean): string {
        const slugifyName = readSharedWindowApi().slugifyName;
        if (typeof slugifyName === "function") {
            return slugifyName.call(window, name, encode);
        }

        const normalized = String(name || "")
            .trim()
            .toLowerCase()
            .normalize("NFKD")
            .replace(/[\u0300-\u036f]/g, "")
            .replace(/\s+/g, "-")
            .replace(/[^a-z0-9-]/g, "")
            .replace(/-+/g, "-")
            .replace(/^-|-$/g, "");
        return encode ? encodeURIComponent(normalized) : decodeURIComponent(normalized);
    }

    function assignQuoteBestRankCandidates(athletes: QuoteAthlete[]): void {
        const rows = Array.isArray(athletes) ? athletes : [];
        rows.forEach(athlete => {
            athlete.bestRankCandidates = [];
            if (isFiniteNumber(athlete.rank)) {
                addQuoteBestRankCandidate(athlete, {
                    rank: athlete.rank,
                    leagueName: "Ultimate League",
                    leagueLabel: "Ultimate League",
                    leagueType: "ultimate",
                    href: "/leaderboard",
                    targetBlank: true,
                    tiePriority: 0
                });
            }
        });

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(rows, hasQuoteBortzRankData, compareQuoteAthleteRank),
            () => ({
                leagueName: "Bortz Age",
                leagueLabel: "Bortz Age leaderboard",
                leagueType: "bortz",
                href: buildQuoteViewHref("bortz"),
                tiePriority: 10
            })
        );

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(rows, athlete => Number.isFinite(athlete.ageReduction), compareQuoteAthleteRankPhenoOnly),
            () => ({
                leagueName: "Pheno Age",
                leagueLabel: "Pheno Age leaderboard",
                leagueType: "pheno",
                href: buildQuoteViewHref("pheno"),
                tiePriority: 11
            })
        );

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(rows, athlete => !hasQuoteBortzRankData(athlete), compareQuoteAthleteRankPhenoOnly),
            () => ({
                leagueName: "Amateur League",
                leagueLabel: "Amateur League",
                leagueType: "amateur",
                href: buildQuoteFiltersHref("Amateur"),
                targetBlank: true,
                tiePriority: -1
            })
        );

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(rows, athlete => Number.isFinite(athlete.phenoAgeImprovement), compareQuoteAthleteRankPhenoImprovement),
            () => ({
                leagueName: "Pheno Improvement",
                leagueLabel: "Pheno Improvement leaderboard",
                leagueType: "pheno-improvement",
                href: buildQuoteViewHref("improvement"),
                tiePriority: 12
            })
        );

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(rows, athlete => Number.isFinite(athlete.bortzAgeImprovement), compareQuoteAthleteRankBortzImprovement),
            () => ({
                leagueName: "Bortz Improvement",
                leagueLabel: "Bortz Improvement leaderboard",
                leagueType: "bortz-improvement",
                href: buildQuoteViewHref("bortz-improvement"),
                tiePriority: 12
            })
        );

        assignQuoteRankedBestCandidates(
            sortedQuoteRankableAthletes(
                rows,
                athlete => athlete.crowdCount >= CROWD_AGE_LEADERBOARD_MINIMUM_GUESS_COUNT && Number.isFinite(athlete.crowdAgeReduction),
                compareQuoteAthleteRankCrowdAge),
            () => ({
                leagueName: "Crowd Age",
                leagueLabel: "Crowd Age leaderboard",
                leagueType: "crowd",
                href: buildQuoteViewHref("crowd"),
                tiePriority: 13
            })
        );

        assignQuoteRankedBestCandidates(
            orderByQuoteNumberDesc(
                rows.filter(athlete => Number.isFinite(athlete.ageReductionPercent)),
                athlete => athlete.ageReductionPercent),
            () => ({
                leagueName: "Pheno pace of aging",
                leagueLabel: "Pheno pace of aging ranking",
                leagueType: "pheno-pace",
                tiePriority: 14
            })
        );

        assignQuoteRankedBestCandidates(
            orderByQuoteNumberAsc(
                rows.filter(athlete => quoteBortzPace(athlete) !== null),
                quoteBortzPace),
            () => ({
                leagueName: "Bortz pace of aging",
                leagueLabel: "Bortz pace of aging ranking",
                leagueType: "bortz-pace",
                tiePriority: 14
            })
        );

        const addGroupedRanks = <T extends string>(
            values: T[],
            predicate: (athlete: QuoteAthlete, value: T) => boolean,
            comparator: (a: QuoteAthlete, b: QuoteAthlete) => number,
            candidateFactory: (athlete: QuoteAthlete, value: T) => QuoteRankCandidateInput
        ): void => {
            values.filter(Boolean).forEach(value => {
                assignQuoteRankedBestCandidates(
                    sortedQuoteRankableAthletes(rows, athlete => predicate(athlete, value), comparator),
                    athlete => candidateFactory(athlete, value)
                );
            });
        };

        const divisions = [...new Set(rows.map(athlete => athlete.division).filter(Boolean))];
        addGroupedRanks(
            divisions,
            (athlete, division) => athlete.division === division,
            compareQuoteAthleteRank,
            (_athlete, division) => ({
                leagueName: division,
                leagueLabel: `${division} League`,
                leagueType: "division",
                href: `/league/${quoteSlugifyName(division, true)}`,
                tiePriority: 20
            })
        );

        const generations = [...new Set(rows.map(athlete => athlete.generation).filter(Boolean))];
        addGroupedRanks(
            generations,
            (athlete, generation) => athlete.generation === generation,
            compareQuoteAthleteRank,
            (_athlete, generation) => ({
                leagueName: generation,
                leagueLabel: `${generation} League`,
                leagueType: "generation",
                href: `/league/${quoteSlugifyName(generation, true)}`,
                tiePriority: 21
            })
        );

        divisions.forEach(division => {
            generations.forEach(generation => {
                assignQuoteRankedBestCandidates(
                    sortedQuoteRankableAthletes(
                        rows,
                        athlete => athlete.division === division && athlete.generation === generation,
                        compareQuoteAthleteRank),
                    () => ({
                        leagueName: `${generation}_${division}`,
                        leagueLabel: `${generation} ${division} League`,
                        leagueType: "combination",
                        href: buildQuoteFiltersHref([generation, division]),
                        tiePriority: 22
                    })
                );
            });
        });

        const exclusiveLeagues = [...new Set(rows.map(athlete => athlete.exclusiveLeague).filter(Boolean))];
        addGroupedRanks(
            exclusiveLeagues,
            (athlete, exclusiveLeague) => athlete.exclusiveLeague === exclusiveLeague,
            compareQuoteAthleteRank,
            (_athlete, exclusiveLeague) => ({
                leagueName: exclusiveLeague,
                leagueLabel: `${exclusiveLeague} League`,
                leagueType: "exclusive",
                href: exclusiveLeague === "Prosperan"
                    ? "/league/prosperan"
                    : buildQuoteFiltersHref(exclusiveLeague),
                tiePriority: 23
            })
        );
    }

    function addQuoteBestRankCandidate(athlete: QuoteAthlete, candidate: QuoteRankCandidateInput): void {
        if (!athlete || !candidate) return;

        const rank = Number(candidate.rank);
        if (!Number.isFinite(rank) || rank < 1) return;

        const normalized: Omit<QuoteRankCandidate, "key"> = {
            rank,
            leagueName: String(candidate.leagueName || candidate.leagueLabel || "").trim(),
            leagueLabel: String(candidate.leagueLabel || candidate.leagueName || "").trim(),
            leagueLabelHtml: candidate.leagueLabelHtml || null,
            leagueType: String(candidate.leagueType || "other").trim(),
            href: candidate.href || null,
            targetBlank: !!candidate.targetBlank,
            tiePriority: isFiniteNumber(candidate.tiePriority) ? candidate.tiePriority : 100
        };
        if (!normalized.leagueName && !normalized.leagueLabel) return;

        if (!Array.isArray(athlete.bestRankCandidates)) {
            athlete.bestRankCandidates = [];
        }

        const key = `${normalized.leagueType}|${normalized.leagueName || normalized.leagueLabel}`;
        const existingIndex = athlete.bestRankCandidates.findIndex(item => item.key === key);
        if (existingIndex >= 0) {
            const existing = athlete.bestRankCandidates[existingIndex];
            if (existing && compareQuoteBestRankCandidates(normalized, existing) < 0) {
                athlete.bestRankCandidates[existingIndex] = { ...normalized, key };
            }
            return;
        }

        athlete.bestRankCandidates.push({ ...normalized, key });
    }

    function compareQuoteBestRankCandidates(a: Omit<QuoteRankCandidate, "key"> | QuoteRankCandidate, b: Omit<QuoteRankCandidate, "key"> | QuoteRankCandidate): number {
        if (!a) return 1;
        if (!b) return -1;

        if (a.rank !== b.rank) return a.rank - b.rank;
        if (a.tiePriority !== b.tiePriority) return a.tiePriority - b.tiePriority;
        return String(a.leagueLabel || a.leagueName || "").localeCompare(String(b.leagueLabel || b.leagueName || ""));
    }

    function computeQuoteAthleteBestRank(athlete: QuoteAthlete | AthleteOption | null): QuoteRankCandidateInput | null {
        if (!athlete || !("bestRankCandidates" in athlete)) return null;
        const candidates = Array.isArray(athlete.bestRankCandidates) ? athlete.bestRankCandidates : [];
        if (!candidates.length && isFiniteNumber(athlete.rank)) {
            return {
                rank: athlete.rank,
                leagueName: "Ultimate League",
                leagueLabel: "Ultimate League",
                leagueType: "ultimate",
                href: "/leaderboard",
                targetBlank: true,
                tiePriority: 0
            };
        }
        return candidates.slice().sort(compareQuoteBestRankCandidates)[0] || null;
    }

    function assignQuoteRankedBestCandidates(
        items: QuoteAthlete[],
        candidateFactory: (athlete: QuoteAthlete, index: number) => QuoteRankCandidateInput
    ): void {
        (Array.isArray(items) ? items : []).forEach((athlete, index) => {
            addQuoteBestRankCandidate(athlete, {
                ...candidateFactory(athlete, index),
                rank: index + 1
            });
        });
    }

    function sortedQuoteRankableAthletes(
        athletes: QuoteAthlete[],
        predicate: (athlete: QuoteAthlete) => boolean,
        comparator: (a: QuoteAthlete, b: QuoteAthlete) => number
    ): QuoteAthlete[] {
        return (Array.isArray(athletes) ? athletes : [])
            .filter(predicate || (() => true))
            .slice()
            .sort(comparator);
    }

    function hasQuoteBortzRankData(athlete: QuoteAthlete): boolean {
        return athlete && athlete.bortzAgeReduction != null && Number.isFinite(athlete.bortzAgeReduction);
    }

    function quoteBortzPace(athlete: QuoteAthlete): number | null {
        const lowestAge = athlete.lowestBortzAge;
        const chronologicalAge = athlete.chronoAtLowestBortzAge;
        if (lowestAge === null || chronologicalAge === null) return null;
        const pace = lowestAge / chronologicalAge;
        return Number.isFinite(pace) ? pace : null;
    }

    function compareQuoteAthleteRank(a: QuoteAthlete, b: QuoteAthlete): number {
        const aHasBortz = hasQuoteBortzRankData(a);
        const bHasBortz = hasQuoteBortzRankData(b);
        if (aHasBortz && !bHasBortz) return -1;
        if (!aHasBortz && bHasBortz) return 1;

        const aRed = (aHasBortz ? a.bortzAgeReduction : a.ageReduction) ?? 0;
        const bRed = (bHasBortz ? b.bortzAgeReduction : b.ageReduction) ?? 0;
        if (aRed < bRed) return -1;
        if (aRed > bRed) return 1;

        return compareQuoteDobAndName(a, b);
    }

    function compareQuoteAthleteRankPhenoOnly(a: QuoteAthlete, b: QuoteAthlete): number {
        const aRed = isFiniteNumber(a.ageReduction) ? a.ageReduction : 0;
        const bRed = isFiniteNumber(b.ageReduction) ? b.ageReduction : 0;
        if (aRed < bRed) return -1;
        if (aRed > bRed) return 1;
        return compareQuoteDobAndName(a, b);
    }

    function compareQuoteAthleteRankPhenoImprovement(a: QuoteAthlete, b: QuoteAthlete): number {
        const aImprovement = isFiniteNumber(a.phenoAgeImprovement) ? a.phenoAgeImprovement : Infinity;
        const bImprovement = isFiniteNumber(b.phenoAgeImprovement) ? b.phenoAgeImprovement : Infinity;
        if (aImprovement < bImprovement) return -1;
        if (aImprovement > bImprovement) return 1;
        return compareQuoteAthleteRankPhenoOnly(a, b);
    }

    function compareQuoteAthleteRankBortzImprovement(a: QuoteAthlete, b: QuoteAthlete): number {
        const aImprovement = isFiniteNumber(a.bortzAgeImprovement) ? a.bortzAgeImprovement : Infinity;
        const bImprovement = isFiniteNumber(b.bortzAgeImprovement) ? b.bortzAgeImprovement : Infinity;
        if (aImprovement < bImprovement) return -1;
        if (aImprovement > bImprovement) return 1;
        return compareQuoteAthleteRank(a, b);
    }

    function compareQuoteAthleteRankCrowdAge(a: QuoteAthlete, b: QuoteAthlete): number {
        const aReduction = isFiniteNumber(a.crowdAgeReduction) ? a.crowdAgeReduction : -Infinity;
        const bReduction = isFiniteNumber(b.crowdAgeReduction) ? b.crowdAgeReduction : -Infinity;
        if (aReduction < bReduction) return -1;
        if (aReduction > bReduction) return 1;

        const aCount = Number.isFinite(a.crowdCount) ? a.crowdCount : 0;
        const bCount = Number.isFinite(b.crowdCount) ? b.crowdCount : 0;
        if (aCount > bCount) return -1;
        if (aCount < bCount) return 1;

        return compareQuoteDobAndName(a, b);
    }

    function compareQuoteDobAndName(a: QuoteAthlete, b: QuoteAthlete): number {
        if (a.dateOfBirth < b.dateOfBirth) return -1;
        if (a.dateOfBirth > b.dateOfBirth) return 1;
        if (a.name < b.name) return -1;
        if (a.name > b.name) return 1;
        return 0;
    }

    function compareQuoteSubmissionDate(a: QuoteSubmissionAge, b: QuoteSubmissionAge): number {
        const timeDiff = a.submittedAt.getTime() - b.submittedAt.getTime();
        return timeDiff !== 0 ? timeDiff : a.index - b.index;
    }

    function orderByQuoteNumberDesc<T>(items: T[], selector: (item: T) => number | null | undefined): T[] {
        return [...items].sort((a, b) => {
            const aValue = selector(a);
            const bValue = selector(b);
            const aRank = isFiniteNumber(aValue) ? aValue : Number.NEGATIVE_INFINITY;
            const bRank = isFiniteNumber(bValue) ? bValue : Number.NEGATIVE_INFINITY;
            return bRank - aRank;
        });
    }

    function orderByQuoteNumberAsc<T>(items: T[], selector: (item: T) => number | null | undefined): T[] {
        return [...items].sort((a, b) => {
            const aValue = selector(a);
            const bValue = selector(b);
            const aRank = isFiniteNumber(aValue) ? aValue : Number.POSITIVE_INFINITY;
            const bRank = isFiniteNumber(bValue) ? bValue : Number.POSITIVE_INFINITY;
            return aRank - bRank;
        });
    }

    function parseQuoteDateOfBirth(dateOfBirth: DateOfBirthParts | undefined): Date | null {
        const year = Number(dateOfBirth?.Year);
        const month = Number(dateOfBirth?.Month);
        const day = Number(dateOfBirth?.Day);
        if (!Number.isFinite(year) || !Number.isFinite(month) || !Number.isFinite(day)) return null;
        const date = new Date(year, month - 1, day);
        return Number.isNaN(date.getTime()) ? null : date;
    }

    function parseQuoteDate(value: string): Date | null {
        const date = new Date(value);
        return Number.isNaN(date.getTime()) ? null : date;
    }

    function calculateQuoteAgeAtDate(dob: Date, date: Date): number {
        const calculateAgeAtDate = readSharedWindowApi().calculateAgeAtDate;
        if (typeof calculateAgeAtDate === "function") {
            try {
                return calculateAgeAtDate.call(window, dob, date);
            } catch (_) {
            }
        }

        const msPerDay = 1000 * 60 * 60 * 24;
        const start = Date.UTC(dob.getFullYear(), dob.getMonth(), dob.getDate());
        const end = Date.UTC(date.getFullYear(), date.getMonth(), date.getDate());
        return Math.round(((end - start) / msPerDay / 365.2425) * 100) / 100;
    }

    function resolveQuoteGeneration(birthYear: number): string {
        if (birthYear >= 1501 && birthYear <= 1600) return "16th Century";
        if (birthYear >= 1928 && birthYear <= 1945) return "Silent Generation";
        if (birthYear >= 1946 && birthYear <= 1964) return "Baby Boomers";
        if (birthYear >= 1965 && birthYear <= 1980) return "Gen X";
        if (birthYear >= 1981 && birthYear <= 1996) return "Millennials";
        if (birthYear >= 1997 && birthYear <= 2012) return "Gen Z";
        if (birthYear >= 2013) return "Gen Alpha";
        return "";
    }

    function toFiniteNumber(value: unknown): number | null {
        const number = Number(value);
        return Number.isFinite(number) ? number : null;
    }

    function isFiniteNumber(value: unknown): value is number {
        return typeof value === "number" && Number.isFinite(value);
    }

    function initAthleteSelectors() {
        const inputs = ["lmxSignupAthlete"]
            .map(optionalInput)
            .filter((input): input is HTMLInputElement => input !== null);
        if (!inputs.length) return;

        inputs.forEach(input => wireAthleteSelector(input));
        void loadAthleteDirectory();
    }

    function wireAthleteSelector(input: HTMLInputElement): void {
        if (athleteSelectors.has(input.id)) return;

        const listId = input.id + "-autocomplete-list";
        const container = input.closest<HTMLElement>(".lmx-athlete-selector");
        input.setAttribute("role", "combobox");
        input.setAttribute("aria-autocomplete", "list");
        input.setAttribute("aria-expanded", "false");
        input.setAttribute("aria-haspopup", "listbox");
        input.setAttribute("aria-controls", listId);
        let currentFocus = -1;
        const selected = document.getElementById(`${input.id}Selected`);
        const clearButton = document.getElementById(`${input.id}Clear`);
        const selector: AthleteSelectorController = {
            input,
            refreshDirectory() {
                input.setAttribute("aria-busy", String(athleteDirectoryState === "loading"));
                input.setCustomValidity?.("");
                if (document.getElementById(listId)) {
                    renderSuggestions(true);
                }
            },
            setValue(value: string) {
                const raw = String(value || "").trim();
                const normalized = normalizeAthleteSlug(raw);
                const match = athleteDirectory.find(a =>
                    normalizeAthleteSlug(a.slug) === normalized ||
                    a.name.toLowerCase() === raw.toLowerCase() ||
                    a.legalName.toLowerCase() === raw.toLowerCase());
                if (match) {
                    select(match);
                    return;
                }

                input.value = raw;
                clearSelection();
                updateSelectedState(null);
            },
            clear() {
                input.value = "";
                clearSelection();
                updateSelectedState(null);
                closeList();
            },
            getPayload() {
                const raw = input.value.trim();
                if (!raw) {
                    input.setCustomValidity?.("");
                    return null;
                }

                const selectedName = input.dataset.athleteName || "";
                if (input.dataset.athleteSlug && raw.toLowerCase() === selectedName.toLowerCase()) {
                    input.setCustomValidity?.("");
                    return input.dataset.athleteSlug;
                }

                const normalized = normalizeAthleteSlug(raw);
                const match = athleteDirectory.find(a =>
                    a.name.toLowerCase() === raw.toLowerCase() ||
                    a.legalName.toLowerCase() === raw.toLowerCase() ||
                    normalizeAthleteSlug(a.slug) === normalized);
                if (match) {
                    select(match);
                    input.setCustomValidity?.("");
                    return match.slug;
                }

                const message = athleteDirectoryState === "error"
                    ? "Couldn't load athletes. Retry the search."
                    : athleteDirectoryState === "loading"
                        ? "Athletes are still loading."
                        : "Select an athlete from the list or clear this field.";
                input.setCustomValidity?.(message);
                input.reportValidity?.();
                input.focus();
                throw new Error(message);
            },
            getSelectedName(): string {
                return input.dataset.athleteName || input.value.trim();
            }
        };

        athleteSelectors.set(input.id, selector);
        selector.setValue(input.value);

        input.addEventListener("input", () => {
            input.setCustomValidity?.("");
            clearSelection();
            updateSelectedState(null);
            renderSuggestions();
        });

        input.addEventListener("focus", () => {
            if (!input.dataset.athleteSlug) renderSuggestions(true);
        });
        container?.addEventListener("focusout", event => {
            // Closing this in-flow list on pointer blur moves the next control before its click lands.
            if (event.relatedTarget instanceof Node && !container.contains(event.relatedTarget)) {
                closeAfterPointerGesture(() => {
                    if (!container.contains(document.activeElement)) closeList();
                });
            }
        });

        container?.addEventListener("keydown", event => {
            if (event.isComposing || pageThroughSuggestion(event)) return;
            if (event.key === "Escape") {
                if (document.getElementById(listId)) event.preventDefault();
                if (event.target !== input) input.focus({ preventScroll: true });
                closeList();
                return;
            }
            if (event.target !== input) return;
            if ((event.key === "ArrowDown" || event.key === "ArrowUp")
                && !document.getElementById(listId) && !input.dataset.athleteSlug) renderSuggestions(true);
            const list = document.getElementById(listId);
            const items = list ? Array.from(list.getElementsByClassName("lmx-athlete-option")) : [];

            if (event.key === "ArrowDown") {
                event.preventDefault();
                currentFocus++;
                setActive(items);
            } else if (event.key === "ArrowUp") {
                event.preventDefault();
                currentFocus--;
                setActive(items);
            } else if (event.key === "Enter" && (currentFocus > -1 || athleteDirectoryState !== "ready")) {
                event.preventDefault();
                const activeItem = items[currentFocus];
                if (!activeItem) return;
                activeItem.dispatchEvent(new MouseEvent("mousedown"));
            } else if (event.key === "Tab" && !list?.querySelector(".lmx-athlete-retry")) {
                closeList();
            }
        });

        document.addEventListener("click", event => {
            if (!container || !event.composedPath().includes(container)) closeList();
        }, true);

        clearButton?.addEventListener("click", () => {
            selector.clear();
            input.focus();
        });

        function renderSuggestions(showInitial = false): void {
            const query = input.value.trim().toLowerCase();
            const terms = query.split(/\s+/).filter(Boolean);
            closeList();
            if (!terms.length && !showInitial) return;

            const list = document.createElement("div");
            list.id = listId;
            list.className = "lmx-athlete-options";
            list.tabIndex = -1;
            input.closest(".lmx-athlete-picker")?.appendChild(list);

            if (athleteDirectoryState !== "ready") {
                list.classList.add("lmx-athlete-feedback");
                const message = document.createElement("span");
                message.id = listId + "-status";
                message.setAttribute("role", "status");
                message.textContent = athleteDirectoryState === "error" ? "Couldn't load athletes" : "Loading athletes…";
                list.appendChild(message);
                input.setAttribute("aria-describedby", message.id);
                if (athleteDirectoryState === "error") {
                    const retry = document.createElement("button");
                    retry.type = "button";
                    retry.className = "lmx-button secondary lmx-compact-button lmx-athlete-retry";
                    retry.textContent = "Retry";
                    retry.addEventListener("click", () => {
                        input.focus({ preventScroll: true });
                        void loadAthleteDirectory();
                    });
                    list.appendChild(retry);
                }
                return;
            }

            list.setAttribute("role", "listbox");
            list.setAttribute("aria-label", "Athlete suggestions");
            input.setAttribute("aria-expanded", "true");
            if (document.activeElement === input && !pointerGesture) scheduleSuggestionRefit();

            const matches = athleteDirectory
                .filter(a => {
                    if (!terms.length) return true;
                    const name = a.name.toLowerCase();
                    const legalName = a.legalName.toLowerCase();
                    const slug = normalizeAthleteSlug(a.slug);
                    return terms.every(term => name.includes(term) || legalName.includes(term) || slug.includes(term));
                })
                .slice(0, 6);

            if (!matches.length) {
                list.innerHTML = `<div class="lmx-athlete-empty" role="option" aria-disabled="true">No listed athlete found</div>`;
                return;
            }

            matches.forEach((athlete, index) => {
                const item = document.createElement("div");
                item.id = listId + "-option-" + index;
                item.className = "lmx-athlete-option";
                item.setAttribute("role", "option");
                item.setAttribute("aria-selected", "false");
                item.innerHTML = `
                    ${athlete.profilePic ? `<img src="${escAttr(athlete.profilePic)}" alt="" loading="lazy">` : "<span class=\"lmx-athlete-fallback\"></span>"}
                    <span><span class="lmx-athlete-name">${highlightMatch(athlete.name, terms[0] || "")}</span><em>${esc(athlete.slug.replace(/_/g, "-"))}</em></span>`;
                item.addEventListener("mousedown", event => {
                    event.preventDefault();
                    select(athlete);
                    closeList();
                });
                list.appendChild(item);
            });
        }

        function select(athlete: AthleteOption): void {
            input.value = athlete.name;
            input.dataset.athleteSlug = athlete.slug;
            input.dataset.athleteName = athlete.name;
            input.setCustomValidity?.("");
            updateSelectedState(athlete);
        }

        function clearSelection(): void {
            delete input.dataset.athleteSlug;
            delete input.dataset.athleteName;
        }

        function updateSelectedState(athlete: AthleteOption | null): void {
            const hasSelection = !!athlete;
            input.classList.toggle("has-athlete-selection", hasSelection);
            clearButton?.classList.toggle("lmx-hidden", !hasSelection && !input.value.trim());

            if (!selected) return;
            selected.classList.toggle("lmx-hidden", !hasSelection);
            selected.innerHTML = hasSelection
                ? `${athlete.profilePic ? `<img src="${escAttr(athlete.profilePic)}" alt="" loading="lazy">` : "<span class=\"lmx-athlete-fallback\"></span>"}
                   <span><strong>${esc(athlete.name)}</strong><em>${esc(athlete.slug.replace(/_/g, "-"))}</em></span>`
                : "";
        }

        function closeList(): void {
            document.getElementById(listId)?.remove();
            input.setAttribute("aria-expanded", "false");
            input.removeAttribute("aria-activedescendant");
            input.removeAttribute("aria-describedby");
            currentFocus = -1;
        }

        function setActive(items: Element[]): void {
            if (!items.length) return;
            items.forEach(item => {
                item.classList.remove("autocomplete-active");
                item.setAttribute("aria-selected", "false");
            });
            if (currentFocus >= items.length) currentFocus = 0;
            if (currentFocus < 0) currentFocus = items.length - 1;
            const activeItem = items[currentFocus];
            if (activeItem) {
                activeItem.setAttribute("aria-selected", "true");
                input.setAttribute("aria-activedescendant", activeItem.id);
            }
            activeItem?.classList.add("autocomplete-active");
            if (activeItem instanceof HTMLElement && activeItem.parentElement) {
                revealInlineSuggestion(activeItem.parentElement, activeItem);
            }
        }
    }

    function getAthleteSelectorPayload(id: string): string | null {
        const selector = athleteSelectors.get(id);
        if (selector) return selector.getPayload();

        const input = optionalInput(id);
        if (!input) return null;

        const raw = input.value.trim();
        if (!raw) return null;

        const message = "Select an athlete from the list or clear this field.";
        input.setCustomValidity?.(message);
        input.reportValidity?.();
        input.focus();
        throw new Error(message);
    }

    function getRequiredAthleteSelectorPayload(id: string): string {
        const input = optionalInput(id);
        const payload = getAthleteSelectorPayload(id);
        if (payload) return payload;

        const message = "Select your athlete profile.";
        input?.setCustomValidity?.(message);
        input?.reportValidity?.();
        input?.focus();
        throw new Error(message);
    }

    function getAthleteSelectorDisplayName(id: string): string {
        const selector = athleteSelectors.get(id);
        if (selector) return selector.getSelectedName();

        const input = optionalInput(id);
        return input?.dataset.athleteName || input?.value.trim() || "";
    }

    function setAthleteSelectorValue(id: string, value: string): void {
        const selector = athleteSelectors.get(id);
        if (selector) {
            selector.setValue(value);
            return;
        }

        const input = optionalInput(id);
        if (input) input.value = value || "";
    }

    function normalizeAthleteSlug(value: unknown): string {
        let raw = String(value || "").trim();
        if (!raw) return "";

        try {
            raw = new URL(raw, window.location.origin).pathname;
        } catch (_) {}

        raw = raw.replace(/^\/+|\/+$/g, "");
        if (raw.toLowerCase().startsWith("athlete/")) raw = raw.slice("athlete/".length);
        return raw
            .trim()
            .replace(/_/g, "-")
            .toLowerCase()
            .replace(/[^a-z0-9-]/g, "-")
            .replace(/-+/g, "-")
            .replace(/^-|-$/g, "");
    }

    function highlightMatch(value: string, term: string): string {
        const text = String(value || "");
        const lower = text.toLowerCase();
        const needle = String(term || "").toLowerCase();
        const index = needle ? lower.indexOf(needle) : -1;
        if (index < 0) return esc(text);

        return `${esc(text.slice(0, index))}<strong>${esc(text.slice(index, index + needle.length))}</strong>${esc(text.slice(index + needle.length))}`;
    }

    function getPendingCheckInDays(state: ParticipantState): EligibleDay[] {
        return ((state && state.eligibleDays) || []).filter(day => !day.existing);
    }

    type Properties<K extends string> = { [P in K]: unknown };

    function hasProperties<K extends string>(value: unknown, ...keys: K[]): value is object & Properties<K> {
        return typeof value === "object" && value !== null && keys.every(key => key in value);
    }

    function isNullableString(value: unknown): value is string | null {
        return value === null || typeof value === "string";
    }

    function isNullableNumber(value: unknown): value is number | null {
        return value === null || typeof value === "number";
    }

    function isArrayOf<T>(value: unknown, guard: (item: unknown) => item is T): value is T[] {
        return Array.isArray(value) && value.every(guard);
    }

    function isDaySummary(value: unknown): value is DaySummary {
        return hasProperties(value, "challengeDay", "date") &&
            typeof value.challengeDay === "number" && typeof value.date === "string";
    }

    function isDayCell(value: unknown): value is DayCell {
        return hasProperties(value, "challengeDay", "checkedIn", "score", "countsForScore", "sleep", "exercise", "nutrition", "vices") &&
            typeof value.challengeDay === "number" && typeof value.checkedIn === "boolean" &&
            isNullableNumber(value.score) && typeof value.countsForScore === "boolean" &&
            isNullableNumber(value.sleep) && isNullableNumber(value.exercise) &&
            isNullableNumber(value.nutrition) && isNullableNumber(value.vices);
    }

    function isCheckInImage(value: unknown): value is CheckInImage {
        return hasProperties(value, "url", "width", "height") &&
            typeof value.url === "string" && typeof value.width === "number" && typeof value.height === "number";
    }

    function isCheckInDraft(value: unknown): value is CheckInDraft {
        return hasProperties(value, "sleep", "exercise", "nutrition", "vices", "note", "images") &&
            typeof value.sleep === "number" && typeof value.exercise === "number" &&
            typeof value.nutrition === "number" && typeof value.vices === "number" &&
            isNullableString(value.note) && isArrayOf(value.images, isCheckInImage);
    }

    function isEligibleDay(value: unknown): value is EligibleDay {
        return hasProperties(value, "challengeDay", "date", "countsForScore", "existing") &&
            typeof value.challengeDay === "number" && typeof value.date === "string" &&
            typeof value.countsForScore === "boolean" && (value.existing === null || isCheckInDraft(value.existing));
    }

    function isParticipantNote(value: unknown): value is ParticipantNote {
        return hasProperties(value, "participantId", "displayName", "challengeDay", "date", "note", "updatedAtUtc", "images") &&
            typeof value.participantId === "string" && typeof value.displayName === "string" &&
            typeof value.challengeDay === "number" && typeof value.date === "string" &&
            isNullableString(value.note) && typeof value.updatedAtUtc === "string" &&
            isArrayOf(value.images, isCheckInImage) &&
            (!hasProperties(value, "lastActivityAtUtc") || typeof value.lastActivityAtUtc === "string") &&
            (!hasProperties(value, "replyCount") || (typeof value.replyCount === "number" && value.replyCount >= 0)) &&
            (!hasProperties(value, "replies") || isArrayOf(value.replies, isDiscussionReply)) &&
            (!hasProperties(value, "kind") || value.kind === "check-in" || value.kind === "participant-joined" || value.kind === "announcement") &&
            (!hasProperties(value, "systemPostId") || isNullableString(value.systemPostId)) &&
            (!hasProperties(value, "advice") || value.advice === null || isAdviceThread(value.advice));
    }

    function isAdviceThread(value: unknown): value is AdviceThread {
        return hasProperties(value, "id", "story", "publishedAtUtc", "activeAdviceReplyId", "replies", "version", "withdrawn") &&
            typeof value.id === "string" && typeof value.story === "string" && typeof value.publishedAtUtc === "string" &&
            isNullableString(value.activeAdviceReplyId) && isArrayOf(value.replies, isDiscussionReply) &&
            typeof value.version === "number" && typeof value.withdrawn === "boolean" &&
            (!hasProperties(value, "betterAdviceParticipantIds") ||
                isArrayOf(value.betterAdviceParticipantIds, (id): id is string => typeof id === "string"));
    }

    function isDiscussionSystemPost(value: unknown): value is DiscussionSystemPost {
        return hasProperties(value, "id", "kind", "participantId", "displayName", "date", "occurredAtUtc", "lastActivityAtUtc", "replyCount", "replies") &&
            typeof value.id === "string" && (value.kind === "participant-joined" || value.kind === "announcement" &&
                hasProperties(value, "announcement") && isDiscussionAnnouncement(value.announcement)) &&
            typeof value.participantId === "string" && typeof value.displayName === "string" &&
            typeof value.date === "string" && typeof value.occurredAtUtc === "string" &&
            typeof value.lastActivityAtUtc === "string" &&
            typeof value.replyCount === "number" && value.replyCount >= 0 &&
            isArrayOf(value.replies, isDiscussionReply);
    }

    function isDiscussionAnnouncement(value: unknown): value is DiscussionAnnouncement {
        return hasProperties(value, "eventId", "title", "content") &&
            typeof value.eventId === "string" && typeof value.title === "string" && typeof value.content === "string";
    }

    function isDiscussionReply(value: unknown): value is DiscussionReply {
        return hasProperties(value, "id", "participantId", "displayName", "body", "createdAtUtc") &&
            typeof value.id === "string" && typeof value.participantId === "string" &&
            typeof value.displayName === "string" && typeof value.body === "string" &&
            typeof value.createdAtUtc === "string" &&
            (!hasProperties(value, "images") || isArrayOf(value.images, isCheckInImage)) &&
            (!hasProperties(value, "editedAtUtc") || isNullableString(value.editedAtUtc)) &&
            (!hasProperties(value, "replyToId") || isNullableString(value.replyToId)) &&
            (!hasProperties(value, "isAdvice") || typeof value.isAdvice === "boolean") &&
            (!hasProperties(value, "adviceRootId") || isNullableString(value.adviceRootId)) &&
            (!hasProperties(value, "adviceRank") || value.adviceRank === null || typeof value.adviceRank === "number") &&
            (!hasProperties(value, "isArchived") || typeof value.isArchived === "boolean") &&
            (!hasProperties(value, "isDeleted") || typeof value.isDeleted === "boolean") &&
            (!hasProperties(value, "replyTo") || value.replyTo === null ||
                hasProperties(value.replyTo, "displayName", "body") && typeof value.replyTo.displayName === "string" && typeof value.replyTo.body === "string");
    }

    function isDiscussionReadContext(value: unknown): value is DiscussionReadContext {
        return hasProperties(value, "activityRevision", "threads") && typeof value.activityRevision === "number" &&
            Number.isSafeInteger(value.activityRevision) && value.activityRevision >= 0 && Array.isArray(value.threads) &&
            value.threads.every(thread => hasProperties(thread, "participantId", "challengeDay", "systemPostId", "unreadCount",
                "firstUnreadReplyId", "hasOpeningMention", "latestRelevantAtUnixMs", "notifications") &&
                typeof thread.participantId === "string" && typeof thread.challengeDay === "number" &&
                isNullableString(thread.systemPostId) && typeof thread.unreadCount === "number" && Number.isSafeInteger(thread.unreadCount) && thread.unreadCount >= 0 &&
                isNullableString(thread.firstUnreadReplyId) && typeof thread.hasOpeningMention === "boolean" &&
                typeof thread.latestRelevantAtUnixMs === "number" && Number.isFinite(thread.latestRelevantAtUnixMs) &&
                Array.isArray(thread.notifications) &&
                thread.notifications.every(item => hasProperties(item, "id", "sourceReplyId", "createdRevision") && typeof item.id === "string" &&
                    isNullableString(item.sourceReplyId) && typeof item.createdRevision === "number" && Number.isSafeInteger(item.createdRevision) && item.createdRevision >= 0));
    }

    function hasValidDiscussionReadContext(value: unknown): boolean {
        return !hasProperties(value, "readContext") || value.readContext === null || isDiscussionReadContext(value.readContext);
    }

    function isDiscussionThreadResult(value: unknown): value is DiscussionThreadResult {
        return hasProperties(value, "note", "systemPost") && hasValidDiscussionReadContext(value) &&
            ((value.note === null && isDiscussionSystemPost(value.systemPost)) || (value.systemPost === null && isParticipantNote(value.note)));
    }

    function isDiscussionReplyPage(value: unknown): value is DiscussionReplyPage {
        return hasProperties(value, "replies", "totalCount", "latestReplyIds", "remainingEarlierReplyCount", "hasEarlier", "nextBeforeCreatedAtUtc", "nextBeforeReplyId") &&
            isArrayOf(value.replies, isDiscussionReply) &&
            typeof value.totalCount === "number" && value.totalCount >= 0 &&
            Array.isArray(value.latestReplyIds) && value.latestReplyIds.every(id => typeof id === "string") &&
            typeof value.remainingEarlierReplyCount === "number" && value.remainingEarlierReplyCount >= 0 &&
            typeof value.hasEarlier === "boolean" &&
            isNullableString(value.nextBeforeCreatedAtUtc) && isNullableString(value.nextBeforeReplyId) && hasValidDiscussionReadContext(value);
    }

    function isDiscussionSearchHit(value: unknown): value is DiscussionSearchHit {
        return hasProperties(value, "thread", "displayName", "excerpt", "replyId", "replyAuthor", "replyCount",
            "lastActivityAtUtc", "needsAdvice", "isUnread", "inRemarks", "isAnnouncement") &&
            hasProperties(value.thread, "participantId", "challengeDay", "systemPostId") &&
            typeof value.thread.participantId === "string" && Number.isSafeInteger(value.thread.challengeDay) &&
            isNullableString(value.thread.systemPostId) && typeof value.displayName === "string" &&
            typeof value.excerpt === "string" && isNullableString(value.replyId) && isNullableString(value.replyAuthor) &&
            Number.isSafeInteger(value.replyCount) && typeof value.lastActivityAtUtc === "string" &&
            typeof value.needsAdvice === "boolean" && typeof value.isUnread === "boolean" &&
            typeof value.inRemarks === "boolean" && typeof value.isAnnouncement === "boolean";
    }

    function isDiscussionFeedSnapshot(value: unknown): value is DiscussionFeedSnapshot {
        return hasProperties(value, "keys", "nextCursor") && Array.isArray(value.keys) && value.keys.length <= DISCUSSION_THREAD_LIMIT &&
            value.keys.every(key => hasProperties(key, "participantId", "challengeDay") && typeof key.participantId === "string" &&
                typeof key.challengeDay === "number" && Number.isInteger(key.challengeDay) && key.challengeDay >= 0 &&
                (!hasProperties(key, "systemPostId") || isNullableString(key.systemPostId))) &&
            (value.nextCursor === null || isDiscussionFeedCursor(value.nextCursor));
    }

    function hasValidDiscussionSnapshot(value: unknown): boolean {
        return !hasProperties(value, "discussionSnapshot") || value.discussionSnapshot === null || isDiscussionFeedSnapshot(value.discussionSnapshot);
    }

    function isDiscussionFeedCursor(value: unknown): value is DiscussionFeedCursor {
        return hasProperties(value, "rankedAtUnixMs", "score", "activityAtUnixMs", "challengeDay", "participantId", "systemPostId") &&
            typeof value.rankedAtUnixMs === "number" && Number.isFinite(value.rankedAtUnixMs) &&
            typeof value.score === "number" && Number.isFinite(value.score) &&
            typeof value.activityAtUnixMs === "number" && Number.isFinite(value.activityAtUnixMs) &&
            typeof value.challengeDay === "number" && Number.isInteger(value.challengeDay) && value.challengeDay >= 0 &&
            typeof value.participantId === "string" && isNullableString(value.systemPostId) &&
            (!hasProperties(value, "needsAdvice") || typeof value.needsAdvice === "boolean") &&
            (["rankingRevision", "readSnapshotRevision", "latestRelevantAtUnixMs"] as const).every(key =>
                !hasProperties(value, key) || value[key] === null || typeof value[key] === "number" && Number.isSafeInteger(value[key]) && value[key] >= 0) &&
            (!hasProperties(value, "hasPersonalUnread") || typeof value.hasPersonalUnread === "boolean");
    }

    function isDiscussionFeedPage(value: unknown): value is DiscussionFeedPage {
        return hasProperties(value, "threads", "nextCursor") &&
            Array.isArray(value.threads) && value.threads.length <= DISCUSSION_BATCH_SIZE &&
            value.threads.every(thread => hasProperties(thread, "note", "systemPost") &&
                ((thread.note === null && isDiscussionSystemPost(thread.systemPost)) ||
                 (thread.systemPost === null && isParticipantNote(thread.note)))) &&
            (value.nextCursor === null || isDiscussionFeedCursor(value.nextCursor)) && hasValidDiscussionReadContext(value);
    }

    function isLeaderboardRow(value: unknown): value is LeaderboardRow {
        return hasProperties(value, "participantId", "displayName", "athleteUrl", "profileImageUrl", "checkedInDays", "totalPoints", "currentStreak", "cells", "badges", "latestCheckInAtUtc", "challengeEmailsStopped", "challengeInactive") &&
            typeof value.participantId === "string" && typeof value.displayName === "string" &&
            isNullableString(value.athleteUrl) && isNullableString(value.profileImageUrl) &&
            typeof value.checkedInDays === "number" && typeof value.totalPoints === "number" &&
            (!("rank" in value) || (typeof value.rank === "number" && Number.isInteger(value.rank) && value.rank > 0)) &&
            (!("hasFullMarks" in value) || typeof value.hasFullMarks === "boolean") &&
            typeof value.currentStreak === "number" && isArrayOf(value.cells, isDayCell) &&
            Array.isArray(value.badges) && value.badges.every(badge => typeof badge === "string") &&
            isNullableString(value.latestCheckInAtUtc) && typeof value.challengeEmailsStopped === "boolean" &&
            typeof value.challengeInactive === "boolean";
    }

    function isPodiumRow(value: unknown): value is PodiumRow {
        return hasProperties(value, "placement", "displayName", "athleteUrl", "profileImageUrl", "checkedInDays", "totalPoints") &&
            typeof value.placement === "number" && typeof value.displayName === "string" &&
            isNullableString(value.athleteUrl) && isNullableString(value.profileImageUrl) &&
            typeof value.checkedInDays === "number" && typeof value.totalPoints === "number";
    }

    function isPublicState(value: unknown): value is PublicState {
        return hasProperties(value, "challengeName", "phase", "signupOpen", "startDate", "signupClosesAtUtc", "endDate", "durationDays", "dailyMaxScore", "days", "leaderboard", "podium", "notes", "slackInviteUrl", "slackRoomUrl") &&
            typeof value.challengeName === "string" && typeof value.phase === "string" &&
            typeof value.signupOpen === "boolean" && typeof value.startDate === "string" &&
            typeof value.signupClosesAtUtc === "string" &&
            typeof value.endDate === "string" && typeof value.durationDays === "number" &&
            typeof value.dailyMaxScore === "number" && isArrayOf(value.days, isDaySummary) &&
            isArrayOf(value.leaderboard, isLeaderboardRow) && isArrayOf(value.podium, isPodiumRow) &&
            isArrayOf(value.notes, isParticipantNote) &&
            (!hasProperties(value, "scoringWindow") || (hasProperties(value.scoringWindow, "startDay", "endDay", "nextClosesAtUtc") &&
                typeof value.scoringWindow.startDay === "number" && Number.isInteger(value.scoringWindow.startDay) && value.scoringWindow.startDay >= 1 &&
                typeof value.scoringWindow.endDay === "number" && Number.isInteger(value.scoringWindow.endDay) && value.scoringWindow.endDay >= 0 &&
                typeof value.scoringWindow.nextClosesAtUtc === "string")) &&
            (!hasProperties(value, "systemDiscussionPosts") || isArrayOf(value.systemDiscussionPosts, isDiscussionSystemPost)) && hasValidDiscussionSnapshot(value) &&
            typeof value.slackInviteUrl === "string" && isNullableString(value.slackRoomUrl);
    }

    function isParticipantSummary(value: unknown): value is ParticipantSummary {
        return hasProperties(value, "id", "email", "displayName", "timeZoneId", "athleteSlug", "athleteUrl", "profileImageUrl", "challengeEmailsStopped", "challengeInactive", "daysIn") &&
            typeof value.id === "string" && typeof value.email === "string" &&
            typeof value.displayName === "string" && typeof value.timeZoneId === "string" &&
            isNullableString(value.athleteSlug) && isNullableString(value.athleteUrl) &&
            isNullableString(value.profileImageUrl) && typeof value.challengeEmailsStopped === "boolean" &&
            typeof value.challengeInactive === "boolean" &&
            typeof value.daysIn === "number";
    }

    function isGardenHabitState(value: unknown): value is GardenHabitState {
        return hasProperties(value, "yesCount", "noCount", "vitality") &&
            typeof value.yesCount === "number" && Number.isInteger(value.yesCount) && value.yesCount >= 0 &&
            typeof value.noCount === "number" && Number.isInteger(value.noCount) && value.noCount >= 0 &&
            typeof value.vitality === "number" && Number.isFinite(value.vitality) &&
            value.vitality >= 0 && value.vitality <= 1;
    }

    function isGardenState(value: unknown): value is GardenState {
        return hasProperties(value, "checkedInDays", "sleep", "exercise", "nutrition", "vices") &&
            typeof value.checkedInDays === "number" && Number.isInteger(value.checkedInDays) && value.checkedInDays >= 0 &&
            isGardenHabitState(value.sleep) && isGardenHabitState(value.exercise) &&
            isGardenHabitState(value.nutrition) && isGardenHabitState(value.vices);
    }

    function isParticipantState(value: unknown): value is ParticipantState {
        return hasProperties(value, "public", "participant", "eligibleDays", "notes", "garden") &&
            isPublicState(value.public) && isParticipantSummary(value.participant) &&
            isArrayOf(value.eligibleDays, isEligibleDay) && isArrayOf(value.notes, isParticipantNote) &&
            isGardenState(value.garden) && hasValidDiscussionReadContext(value) && hasValidDiscussionSnapshot(value) &&
            (!hasProperties(value, "systemDiscussionPosts") || isArrayOf(value.systemDiscussionPosts, isDiscussionSystemPost)) &&
            (!hasProperties(value, "pendingAdvicePrompt") || value.pendingAdvicePrompt === null ||
                hasProperties(value.pendingAdvicePrompt, "id", "challengeDay", "date", "version") &&
                typeof value.pendingAdvicePrompt.id === "string" && typeof value.pendingAdvicePrompt.challengeDay === "number" &&
                typeof value.pendingAdvicePrompt.date === "string" &&
                typeof value.pendingAdvicePrompt.version === "number" &&
                (!hasProperties(value.pendingAdvicePrompt, "checkInNote") || isNullableString(value.pendingAdvicePrompt.checkInNote))) &&
            (!hasProperties(value, "updatedDiscussionThread") || value.updatedDiscussionThread === null || isParticipantNote(value.updatedDiscussionThread));
    }

    function isEmailActionResult(value: unknown): value is EmailActionResult {
        return hasProperties(value, "success", "message") && value.success === true &&
            typeof value.message === "string" && value.message.trim().length > 0;
    }

    function isAccessResult(value: unknown): value is AccessResult {
        return hasProperties(value, "accessToken", "state") &&
            typeof value.accessToken === "string" && value.accessToken.trim().length > 0 && isParticipantState(value.state);
    }

    function invalidApiResponse(url: string): Error {
        if (url === `${API}/check-in`) return new UnconfirmedCheckInError();
        return new Error(`${url} returned an unexpected response shape.`);
    }

    async function getJson(url: `${typeof API}/state`): Promise<PublicState>;
    async function getJson(url: string): Promise<unknown>;
    async function getJson(url: string): Promise<unknown> {
        const data = await requestJson(url, { headers: { "Accept": "application/json" } });
        if (url === `${API}/state` && !isPublicState(data)) throw invalidApiResponse(url);
        return data;
    }

    async function postJson(url: `${typeof API}/signup` | `${typeof API}/resend` | `${typeof API}/stop-emails`, payload: object): Promise<EmailActionResult>;
    async function postJson(url: `${typeof API}/confirm`, payload: object): Promise<AccessResult>;
    async function postJson(url: `${typeof API}/check-in/receipt`, payload: object): Promise<CheckInReceipt>;
    async function postJson(url: `${typeof API}/discussion/replies/page`, payload: object): Promise<DiscussionReplyPage>;
    async function postJson(url: `${typeof API}/discussion/search`, payload: object): Promise<{ results: DiscussionSearchHit[]; total: number }>;
    async function postJson(url: `${typeof API}/discussion/feed`, payload: object): Promise<DiscussionFeedPage>;
    async function postJson(url: `${typeof API}/discussion/thread`, payload: object): Promise<DiscussionThreadResult>;
    async function postJson(url: `${typeof API}/discussion/read`, payload: object): Promise<DiscussionReadResult>;
    async function postJson(url: `${typeof API}/discussion/replies/edit`, payload: object): Promise<DiscussionReply>;
    async function postJson(
        url: `${typeof API}/edit` | `${typeof API}/participant` | `${typeof API}/check-in` | `${typeof API}/discussion/replies` | `${typeof API}/discussion/replies/delete` | `${typeof API}/discussion/post/edit` | `${typeof API}/advice/publish` | `${typeof API}/advice/dismiss` | `${typeof API}/advice/edit`,
        payload: object
    ): Promise<ParticipantState>;
    async function postJson(url: string, payload: object): Promise<unknown>;
    async function postJson(url: string, payload: object): Promise<unknown> {
        const attempt = url === `${API}/signup` || url === `${API}/resend`
            ? await window.beginFormSubmission(url, payload) : null;
        const data = await requestJson(url, {
            method: "POST",
            headers: {
                "Accept": "application/json",
                "Content-Type": "application/json",
                ...(attempt ? { "Idempotency-Key": attempt.id } : {})
            },
            body: JSON.stringify(payload)
        }, url === `${API}/check-in/receipt` ? 5000 : REQUEST_TIMEOUT_MS);
        if (url === `${API}/check-in/receipt`) {
            if (typeof data === "boolean") return { received: data, photoNames: [] };
            if (!hasProperties(data, "received", "photoNames") || typeof data.received !== "boolean" ||
                !Array.isArray(data.photoNames) || !data.photoNames.every(name => typeof name === "string")) throw invalidApiResponse(url);
        }
        if ((url === `${API}/signup` || url === `${API}/resend` || url === `${API}/stop-emails`) && !isEmailActionResult(data)) {
            throw new ApiTransportError("Couldn’t confirm the email was sent. Try again.");
        }
        attempt?.confirmed();
        if (url === `${API}/confirm` && !isAccessResult(data)) throw invalidApiResponse(url);
        if (url === `${API}/discussion/replies/page` && !isDiscussionReplyPage(data)) throw invalidApiResponse(url);
        if (url === `${API}/discussion/search` && !(hasProperties(data, "results", "total") &&
            isArrayOf(data.results, isDiscussionSearchHit) && Number.isSafeInteger(data.total))) throw invalidApiResponse(url);
        if (url === `${API}/discussion/feed` && !isDiscussionFeedPage(data)) throw invalidApiResponse(url);
        if (url === `${API}/discussion/thread` && !isDiscussionThreadResult(data)) throw invalidApiResponse(url);
        if (url === `${API}/discussion/read` && !(hasProperties(data, "acknowledgedIds", "readContext") &&
            Array.isArray(data.acknowledgedIds) && data.acknowledgedIds.every(id => typeof id === "string") && isDiscussionReadContext(data.readContext)))
            throw invalidApiResponse(url);
        if (url === `${API}/discussion/replies/edit` && !isDiscussionReply(data)) throw invalidApiResponse(url);
        if ((url === `${API}/edit` || url === `${API}/participant` || url === `${API}/check-in` || url === `${API}/discussion/replies` || url === `${API}/discussion/replies/delete` || url === `${API}/discussion/post/edit` || url.startsWith(`${API}/advice/`)) && !isParticipantState(data)) {
            throw invalidApiResponse(url);
        }
        return data;
    }

    async function postForm(url: `${typeof API}/discussion/replies/edit`, formData: FormData): Promise<DiscussionReply>;
    async function postForm(url: `${typeof API}/check-in` | `${typeof API}/profile-picture` | `${typeof API}/discussion/replies` | `${typeof API}/discussion/post/edit`, formData: FormData): Promise<ParticipantState>;
    async function postForm(url: string, formData: FormData): Promise<ParticipantState | DiscussionReply> {
        const data = await requestJson(url, {
            method: "POST",
            headers: { "Accept": "application/json" },
            body: formData
        });
        if (url === `${API}/discussion/replies/edit`) {
            if (isDiscussionReply(data)) return data;
        } else if (isParticipantState(data)) return data;
        throw invalidApiResponse(url);
    }

    // Only errors from a parsed API response carry a user-facing message and the shared `status` property.
    class ApiTransportError extends Error {
        readonly httpStatus: number;
        constructor(message: string, httpStatus = 0) {
            super(message);
            this.httpStatus = httpStatus;
        }
    }

    async function requestJson(url: string, options: RequestInit, timeoutMs = REQUEST_TIMEOUT_MS): Promise<unknown> {
        if (options.method === "POST" && ["signup", "resend", "edit", "profile-picture", "check-in",
            "discussion/post/edit", "discussion/replies", "discussion/replies/edit"].some(action => url === API + "/" + action)) {
            const ticket = await window.formTicket(url);
            options = { ...options, headers: { ...options.headers, ...ticket } };
        }
        const controller = typeof AbortController !== "undefined" ? new AbortController() : null;
        const timer = controller
            ? window.setTimeout(() => controller.abort(), timeoutMs)
            : null;

        try {
            const response = await fetch(url, {
                ...options,
                ...(options.method === "POST" ? { redirect: "error" } : {}),
                ...(controller ? { signal: controller.signal } : {})
            });
            if (options.method === "POST" && response.ok && response.status !== 200) {
                throw new ApiTransportError("Couldn’t confirm the change. Try again.", response.status);
            }
            const result = await readJsonResponse(response, url);
            if (options.method === "POST" && hasProperties(result, "success") && result.success !== true) {
                throw new ApiTransportError("Couldn’t confirm the change. Try again.", response.status);
            }
            return result;
        } catch (err) {
            if (controller?.signal.aborted || (hasStringProperty(err, "name") && err.name === "AbortError")) throw new ApiTransportError("Request timed out");
            if (err instanceof TypeError) throw new ApiTransportError(err.message);
            throw err;
        } finally {
            if (timer) window.clearTimeout(timer);
        }
    }

    async function readJsonResponse(response: Response, url: string): Promise<unknown> {
        const text = await response.text();
        const contentType = response.headers.get("content-type") || "";
        let data: unknown = {};
        if (text) {
            try {
                data = JSON.parse(text);
            } catch (_) {
                const target = String(url || response.url || "request");
                const typeLabel = contentType ? ` (${contentType})` : "";
                throw new ApiTransportError(`${target} returned ${response.status || "a non-JSON response"}${typeLabel}.`, response.status);
            }
        }

        if (!response.ok) {
            const fallback = response.statusText || (response.status ? `HTTP ${response.status}` : "Request failed");
            const message = typeof data === "string" && data.trim()
                ? data.trim()
                : hasStringProperty(data, "message") && data.message.trim()
                    ? data.message.trim()
                    : Array.isArray(data)
                        ? data.filter(value => typeof value === "string").map(value => value.trim()).filter(Boolean).join("\n")
                        : "";
            throw Object.assign(new Error(message || fallback), { status: response.status,
                code: hasStringProperty(data, "code") ? data.code : "",
                currentBody: hasStringProperty(data, "currentBody") ? data.currentBody : null });
        }
        return data;
    }

    function hasStringProperty<K extends string>(value: unknown, key: K): value is object & { [P in K]: string } {
        return hasProperties(value, key) && typeof value[key] === "string";
    }

    function isAuthFailure(err: unknown): boolean {
        if (!(err instanceof Error) || !hasProperties(err, "status")) return false;
        const status = err.status;
        return status === 401 || status === 403;
    }

    async function withButton(button: HTMLButtonElement | null, work: ButtonWork, busyText: string): Promise<void> {
        if (!button) return;
        if (button.disabled || button.getAttribute("aria-busy") === "true") return;

        const original = button.innerHTML;
        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        button.innerHTML = `<i class="fas fa-spinner fa-spin" aria-hidden="true"></i>${busyText}`;
        try {
            await work();
        } catch (err) {
            const status = button.closest("form")?.querySelector(".lmx-status");
            if (status) {
                status.textContent = messageOf(err);
                status.classList.add("error");
                status.classList.remove("success");
            }
        } finally {
            button.disabled = false;
            button.removeAttribute("aria-busy");
            button.innerHTML = original;
        }
    }

    function fillTimeZones(select: HTMLSelectElement): void {
        const current = getBrowserTimeZone();
        select.innerHTML = getAvailableTimeZones(current)
            .filter(Boolean)
            .map(zone => `<option value="${escAttr(zone)}">${esc(zone)}</option>`)
            .join("");
        setDefaultTimezone(select);
    }

    function finishPointerGesture(): void {
        pointerGesture = false;
        const closers = Array.from(pendingPointerBlurClosers);
        pendingPointerBlurClosers.clear();
        closers.forEach(close => close());
    }

    function closeAfterPointerGesture(close: () => void): void {
        // Preserve the pressed control's position until click dispatch, with no timer race.
        if (pointerGesture) pendingPointerBlurClosers.add(close);
        else close();
    }

    let suggestionRefitFrame = 0;
    function scheduleSuggestionRefit(): void {
        if (suggestionRefitFrame || (!document.activeElement?.matches("[aria-activedescendant], #lmxSignupAthlete[aria-expanded=true]")
            && !document.querySelector("[data-timezone-picker].open"))) return;
        suggestionRefitFrame = requestAnimationFrame(() => {
            suggestionRefitFrame = 0;
            const picker = document.querySelector<HTMLElement>("[data-timezone-picker].open");
            if (picker) fitTimeZonePicker(picker);
            else refitInlineSuggestions();
        });
    }

    function initSuggestionPickers(): void {
        window.addEventListener("resize", scheduleSuggestionRefit);
        window.visualViewport?.addEventListener("resize", scheduleSuggestionRefit);

        document.querySelectorAll<HTMLElement>("[data-timezone-picker]").forEach(picker => {
            if (picker.dataset.wired === "true") return;
            picker.dataset.wired = "true";
            const button = picker.querySelector(".lmx-timezone-button");
            const input = picker.querySelector<HTMLInputElement>(".lmx-timezone-search input");
            const select = getTimeZoneSelect(picker);

            button?.addEventListener("click", () => toggleTimeZonePicker(picker));
            if (input) {
                const refresh = (event: Event) => {
                    if (event instanceof InputEvent && event.isComposing) return;
                    if (!picker.classList.contains("open")) return;
                    renderTimeZoneOptions(picker, input.value);
                    scheduleSuggestionRefit();
                };
                input.addEventListener("input", refresh);
                input.addEventListener("compositionend", refresh);
            }
            picker.addEventListener("keydown", event => handleTimeZonePickerKeydown(event, picker));
            picker.addEventListener("focusout", event => {
                // A pointer can blur the search without moving focus; let its click finish first.
                if (event.relatedTarget instanceof Node && !picker.contains(event.relatedTarget)) {
                    closeAfterPointerGesture(() => {
                        if (!picker.contains(document.activeElement)) closeTimeZonePicker(picker);
                    });
                }
            });
            select?.addEventListener("change", () => syncTimeZonePicker(picker));
            syncTimeZonePicker(picker);
        });

        document.addEventListener("click", event => {
            document.querySelectorAll<HTMLElement>("[data-timezone-picker].open").forEach(picker => {
                if (!(event.target instanceof Node) || !picker.contains(event.target)) closeTimeZonePicker(picker);
            });
        });
    }

    function getTimeZoneSelect(picker: HTMLElement): HTMLSelectElement | null {
        const id = picker?.dataset?.selectId || "";
        return id ? optionalSelect(id) : null;
    }

    function toggleTimeZonePicker(picker: HTMLElement): void {
        if (picker.classList.contains("open")) {
            closeTimeZonePicker(picker);
        } else {
            openTimeZonePicker(picker);
        }
    }

    // The keyboard can shrink the visual viewport while vh stays unchanged.
    // Fit the picker without returning a manually scrolled list to its highlight.
    function fitTimeZonePicker(picker: HTMLElement, keyboardOption?: HTMLElement): void {
        const popover = picker.querySelector<HTMLElement>(".lmx-timezone-popover");
        const list = picker.querySelector<HTMLElement>(".lmx-timezone-list");
        if (!popover || !list || popover.hidden || !picker.getClientRects().length) return;
        const active = keyboardOption ?? window.lwcVisibleOption?.(list);
        const topEdge = Math.max(window.visualViewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(picker) ?? 0);
        const bottomEdge = window.lwcPopupBottom?.(picker) ?? innerHeight;
        const tight = bottomEdge - topEdge < 144;
        popover.classList.toggle("lmx-timezone-compact", tight);
        const top = topEdge + (tight ? 1 : 12);
        const bottom = bottomEdge - (tight ? 1 : 12);
        const frame = popover.offsetHeight - list.offsetHeight;
        list.style.setProperty("--lmx-zone-room", Math.max(46, Math.floor(bottom - top - frame)) + "px");
        const box = popover.getBoundingClientRect();
        const delta = box.top < top || box.height > bottom - top ? box.top - top : Math.max(0, box.bottom - bottom);
        if (Math.abs(delta) > 1) window.scrollBy({ top: delta, behavior: "instant" });
        if (active) window.lwcKeepPanelFocusVisible?.(list, active);
    }

    function openTimeZonePicker(picker: HTMLElement): void {
        document.querySelectorAll<HTMLElement>("[data-timezone-picker].open").forEach(openPicker => {
            if (openPicker !== picker) closeTimeZonePicker(openPicker);
        });
        picker.classList.add("open");
        const button = picker.querySelector(".lmx-timezone-button");
        const popover = picker.querySelector<HTMLElement>(".lmx-timezone-popover");
        const input = picker.querySelector<HTMLInputElement>(".lmx-timezone-search input");
        button?.setAttribute("aria-expanded", "true");
        input?.setAttribute("aria-expanded", "true");
        if (popover) popover.hidden = false;
        if (input) {
            input.value = "";
            renderTimeZoneOptions(picker, "");
            requestAnimationFrame(() => {
                if (!picker.classList.contains("open")) return;
                fitTimeZonePicker(picker);
                input.focus({ preventScroll: true });
            });
        }
    }

    function closeTimeZonePicker(picker: HTMLElement): void {
        picker.classList.remove("open");
        picker.querySelector(".lmx-timezone-button")?.setAttribute("aria-expanded", "false");
        const input = picker.querySelector(".lmx-timezone-search input");
        input?.setAttribute("aria-expanded", "false");
        input?.removeAttribute("aria-activedescendant");
        const popover = picker.querySelector<HTMLElement>(".lmx-timezone-popover");
        if (popover) popover.hidden = true;
    }

    function syncTimeZonePicker(picker: HTMLElement): void {
        const select = getTimeZoneSelect(picker);
        const display = picker.querySelector("[data-timezone-display]");
        const offset = picker.querySelector("[data-timezone-offset]");
        const value = select?.value || "UTC";
        if (display) display.textContent = timeZoneDisplayName(value);
        if (offset) offset.textContent = timeZoneOffsetLabel(value);
    }

    function renderTimeZoneOptions(picker: HTMLElement, query: string): void {
        const select = getTimeZoneSelect(picker);
        const list = picker.querySelector<HTMLElement>(".lmx-timezone-list");
        if (!select || !list) return;
        list.scrollTop = 0;
        const selected = select.value || "UTC";
        const terms = normalizeTimeZoneQuery(query).split(" ").filter(Boolean);
        const zones = Array.from(select.options).map(option => option.value).filter(Boolean);
        const matches = zones
            .map(zone => ({ zone, score: timeZoneMatchScore(zone, terms, selected) }))
            .filter(item => item.score > 0)
            .sort((a, b) => b.score - a.score || a.zone.localeCompare(b.zone));

        // Consecutive prefixes often produce the same options. Keep those
        // controls in place; refresh their offsets when the current minute changes.
        const renderKey = `${Math.floor(Date.now() / 60000)}\n${matches.map(item => item.zone).join("\n")}`;
        if (timeZoneRenderKeys.get(list) === renderKey) {
            setActiveTimeZoneOption(picker, list.querySelector<HTMLElement>(".lmx-timezone-option"));
            return;
        }
        list.innerHTML = matches.length
            ? matches.map((item, index) => timeZoneOptionHtml(item.zone, `${list.id}-option-${index}`)).join("")
            : `<div class="lmx-timezone-empty">No timezone found</div>`;

        list.querySelectorAll<HTMLElement>(".lmx-timezone-option").forEach(option => {
            option.addEventListener("click", () => chooseTimeZone(picker, option.dataset.timeZone || "UTC"));
        });
        timeZoneRenderKeys.set(list, renderKey);
        setActiveTimeZoneOption(picker, list.querySelector<HTMLElement>(".lmx-timezone-option"));
    }

    function timeZoneOptionHtml(zone: string, id: string): string {
        return `<button type="button" tabindex="-1" id="${escAttr(id)}" class="lmx-timezone-option" role="option" data-time-zone="${escAttr(zone)}" aria-selected="false">
            <span>${esc(timeZoneDisplayName(zone))}</span>
            <small>${esc(zone)} · ${esc(timeZoneOffsetLabel(zone))}</small>
        </button>`;
    }

    function setActiveTimeZoneOption(picker: HTMLElement, active: HTMLElement | null): void {
        picker.querySelectorAll<HTMLElement>(".lmx-timezone-option").forEach(option => {
            option.classList.toggle("active", option === active);
            const selected = option === active ? "true" : "false";
            if (option.getAttribute("aria-selected") !== selected) option.setAttribute("aria-selected", selected);
        });
        const input = picker.querySelector(".lmx-timezone-search input");
        if (active) input?.setAttribute("aria-activedescendant", active.id);
        else input?.removeAttribute("aria-activedescendant");
    }

    function chooseTimeZone(picker: HTMLElement, zone: string): void {
        const select = getTimeZoneSelect(picker);
        if (!select) return;
        setSelectValue(select, zone);
        select.dispatchEvent(new Event("change", { bubbles: true }));
        closeTimeZonePicker(picker);
        picker.querySelector<HTMLButtonElement>(".lmx-timezone-button")?.focus();
    }

    function handleTimeZonePickerKeydown(event: KeyboardEvent, picker: HTMLElement): void {
        if (event.isComposing || pageThroughSuggestion(event)) return;
        const button = picker.querySelector<HTMLButtonElement>(".lmx-timezone-button");
        const input = picker.querySelector<HTMLInputElement>(".lmx-timezone-search input");
        const isArrow = event.key === "ArrowDown" || event.key === "ArrowUp";
        if (event.target === button && isArrow) {
            event.preventDefault();
            if (picker.classList.contains("open")) input?.focus({ preventScroll: true });
            else openTimeZonePicker(picker);
            return;
        }
        if (!picker.classList.contains("open")) return;
        if (event.key === "Escape") {
            event.preventDefault();
            event.stopPropagation();
            closeTimeZonePicker(picker);
            button?.focus();
            return;
        }
        if (event.key === "Tab" && event.shiftKey && event.target === input) {
            event.preventDefault();
            closeTimeZonePicker(picker);
            button?.focus();
            return;
        }
        if (event.target === button) return;
        const options = Array.from(picker.querySelectorAll<HTMLElement>(".lmx-timezone-option"));
        if (event.key === "Enter" && event.target === input) {
            event.preventDefault();
            const active = picker.querySelector<HTMLElement>(".lmx-timezone-option.active") || options[0];
            if (active) chooseTimeZone(picker, active.dataset.timeZone || "UTC");
            return;
        }
        if (!isArrow) return;
        event.preventDefault();
        if (!options.length) return;
        const current = Math.max(0, options.findIndex(option => option.classList.contains("active")));
        const next = event.key === "ArrowDown"
            ? (current + 1) % options.length
            : (current - 1 + options.length) % options.length;
        const active = options[next];
        if (!active) return;
        setActiveTimeZoneOption(picker, active);
        input?.focus({ preventScroll: true });
        // Restoring the full list from one match can expand the picker
        // between a viewport resize and the first keyboard selection.
        fitTimeZonePicker(picker, active);
    }

    function getAvailableTimeZones(current: string): string[] {
        const zones = getRuntimeTimeZones().map(preferredTimeZoneId);
        const sorted = Array.from(new Set(["UTC", ...zones]))
            .filter(Boolean)
            .sort((a, b) => a.localeCompare(b));
        return Array.from(new Set([preferredTimeZoneId(current || "UTC"), ...sorted]));
    }

    function getRuntimeTimeZones(): string[] {
        return typeof Intl.supportedValuesOf === "function"
            ? Intl.supportedValuesOf("timeZone")
            : FALLBACK_TIME_ZONES;
    }

    function preferredTimeZoneId(zone: string): string {
        const candidate = zone || "UTC";
        return getPreferredTimeZoneIds().get(candidate) || candidate;
    }

    function getPreferredTimeZoneIds(): Map<string, string> {
        if (!preferredTimeZoneIds) {
            const runtimeTimeZones = new Set(getRuntimeTimeZones());
            preferredTimeZoneIds = new Map<string, string>();
            for (const preferredId of getTimeZoneCountryCodes().keys()) {
                if (runtimeTimeZones.has(preferredId)) continue;
                const runtimeId = resolveTimeZoneId(preferredId);
                if (runtimeId && runtimeId !== preferredId && runtimeTimeZones.has(runtimeId)) {
                    preferredTimeZoneIds.set(runtimeId, preferredId);
                }
            }
        }
        return preferredTimeZoneIds;
    }

    function resolveTimeZoneId(zone: string): string {
        try {
            return new Intl.DateTimeFormat("en", { timeZone: zone }).resolvedOptions().timeZone || zone;
        } catch (_) {
            return "";
        }
    }

    function setDefaultTimezone(select: HTMLSelectElement): void {
        setSelectValue(select, getBrowserTimeZone());
    }

    function getBrowserTimeZone(): string {
        return preferredTimeZoneId(Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC");
    }

    function setSelectValue(select: HTMLSelectElement, value: string): void {
        const candidate = preferredTimeZoneId(value || "UTC");
        if (!Array.from(select.options).some(option => option.value === candidate)) {
            const option = document.createElement("option");
            option.value = candidate;
            option.textContent = candidate;
            select.appendChild(option);
        }
        select.value = candidate;
        const picker = Array.from(document.querySelectorAll<HTMLElement>("[data-timezone-picker]"))
            .find(candidatePicker => candidatePicker.dataset.selectId === select.id);
        if (picker) syncTimeZonePicker(picker);
    }

    function timeZoneMatchScore(zone: string, terms: string[], selected: string): number {
        if (!terms.length) return zone === selected ? 1000 : 1;
        const haystack = normalizeTimeZoneQuery(`${zone} ${timeZoneDisplayName(zone)} ${timeZoneCountryLabel(zone, true)}`);
        let score = zone === selected ? 8 : 0;
        for (const term of terms) {
            const index = haystack.indexOf(term);
            if (index < 0) return 0;
            score += index === 0 ? 80 : 50;
            if (haystack.includes(`/${term}`) || haystack.includes(` ${term}`)) score += 25;
        }
        return score;
    }

    function normalizeTimeZoneQuery(value: string): string {
        return String(value || "")
            .normalize("NFD")
            .replace(/\p{M}/gu, "")
            .toLowerCase()
            .replace(/[_/-]+/g, " ")
            .replace(/[^a-z0-9+ ]+/g, "")
            .trim();
    }

    function timeZoneDisplayName(zone: string): string {
        if (!zone) return "UTC";
        const preferredZone = preferredTimeZoneId(zone);
        const parts = String(preferredZone).split("/");
        const city = (parts[parts.length - 1] || preferredZone).replace(/_/g, " ");
        const country = timeZoneCountryLabel(preferredZone, false).split(", ")[0] || "";
        return country ? `${city}, ${country}` : city;
    }

    function timeZoneCountryLabel(zone: string, includeAll: boolean): string {
        const codes = getTimeZoneCountryCodes().get(preferredTimeZoneId(zone)) || [];
        const names = codes
            .map(code => {
                try {
                    regionDisplayNames ||= new Intl.DisplayNames(["en"], { type: "region" });
                    return regionDisplayNames.of(code) || code;
                } catch (_) {
                    return code;
                }
            })
            .filter(Boolean);
        if (includeAll) return names.join(", ");
        return names[0] || "";
    }

    function getTimeZoneCountryCodes(): Map<string, string[]> {
        if (!timeZoneCountryCodes) {
            timeZoneCountryCodes = new Map(TIME_ZONE_COUNTRY_DATA.split("|").map(serializedEntry => {
                const [zone, codes] = serializedEntry.split("=");
                const mapEntry: [string, string[]] = [zone || "", String(codes || "").split(",").filter(Boolean)];
                return mapEntry;
            }));
        }
        return timeZoneCountryCodes;
    }

    function timeZoneOffsetLabel(zone: string): string {
        const now = new Date();
        const minute = Math.floor(now.getTime() / 60000);
        if (minute !== timeZoneOffsetMinute) {
            timeZoneOffsetMinute = minute;
            timeZoneOffsetLabels.clear();
        }
        let label = timeZoneOffsetLabels.get(zone);
        if (label !== undefined) return label;
        try {
            const parts = new Intl.DateTimeFormat("en-US", {
                timeZone: zone,
                timeZoneName: "shortOffset",
                hour: "2-digit",
                minute: "2-digit"
            }).formatToParts(now);
            label = parts.find(part => part.type === "timeZoneName")?.value || zone;
        } catch (_) {
            label = zone || "UTC";
        }
        timeZoneOffsetLabels.set(zone, label);
        return label;
    }


    function phaseLabel(phase: string | undefined): string {
        switch (phase) {
            case "signup": return "Signup open";
            case "roster": return "Getting ready";
            case "active": return "Live";
            default: return "loading";
        }
    }

    function isPreStartSignup(state: Partial<PublicState>): boolean {
        return !!state && state.phase === "signup";
    }

    function formatDateLabel(value: string): string {
        const date = parseIsoDate(value);
        if (!date) return value || "";
        return new Intl.DateTimeFormat("en-US", { timeZone: "UTC", weekday: "long", month: "short", day: "numeric" }).format(date);
    }

    function formatShortDateLabel(value: string): string {
        const date = parseIsoDate(value);
        if (!date) return value || "";
        return new Intl.DateTimeFormat("en-US", { timeZone: "UTC", weekday: "short", month: "short", day: "numeric" }).format(date);
    }

    function checkInDayLabel(day: EligibleDay): string {
        const today = isoDateInTimeZone(new Date(), getParticipantTimeZone());
        return day.date === datePlusDays(today, -1) ? "Yesterday" : `Day ${day.challengeDay}`;
    }

    function isoDateInTimeZone(date: Date, timeZoneId: string): string {
        try {
            const parts = new Intl.DateTimeFormat("en-US", {
                timeZone: timeZoneId,
                year: "numeric",
                month: "2-digit",
                day: "2-digit"
            }).formatToParts(date);
            const read = (type: Intl.DateTimeFormatPartTypes) => parts.find(part => part.type === type)?.value || "";
            const year = read("year");
            const month = read("month");
            const day = read("day");
            if (year && month && day) return `${year}-${month}-${day}`;
        } catch (_) {
        }
        return date.toISOString().slice(0, 10);
    }

    function formatCheckInDate(value: string): string {
        return formatDateLabel(value);
    }

    function formatWeekday(value: string): string {
        const date = parseIsoDate(value);
        if (!date) return value || "";
        return new Intl.DateTimeFormat("en-US", { timeZone: "UTC", weekday: "short" }).format(date);
    }

    function parseIsoDate(value: string | undefined): Date | null {
        const parts = String(value || "").split("-").map(Number);
        if (parts.length !== 3 || parts.some(Number.isNaN)) return null;
        const year = parts[0];
        const month = parts[1];
        const day = parts[2];
        if (year === undefined || month === undefined || day === undefined) return null;
        return new Date(Date.UTC(year, month - 1, day, 12, 0, 0));
    }

    function datePlusDays(value: string, days: number): string {
        const parts = String(value || "").split("-").map(Number);
        if (parts.length !== 3 || parts.some(Number.isNaN)) return value || "";
        const year = parts[0];
        const month = parts[1];
        const day = parts[2];
        if (year === undefined || month === undefined || day === undefined) return value || "";
        const date = new Date(Date.UTC(year, month - 1, day + days, 12, 0, 0));
        return date.toISOString().slice(0, 10);
    }

    function formatDateTime(value: string, timeZoneId: string): string {
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) return value || "";
        const options: Intl.DateTimeFormatOptions = {
            weekday: "short",
            month: "short",
            day: "numeric",
            hour: "2-digit",
            minute: "2-digit",
            timeZoneName: "short"
        };
        const timeZone = normalizeDisplayTimeZone(timeZoneId);
        if (timeZone) options.timeZone = timeZone;
        return new Intl.DateTimeFormat("en-US", options).format(date);
    }

    function getParticipantTimeZone(): string {
        return participantState?.participant?.timeZoneId || Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
    }

    function normalizeDisplayTimeZone(timeZoneId: string): string | null {
        const value = String(timeZoneId || "").trim();
        if (!value) return null;
        try {
            new Intl.DateTimeFormat("en-US", { timeZone: value }).format(new Date());
            return value;
        } catch {
            return null;
        }
    }

    function setStatus(id: string, message: string, isError: boolean): void {
        const el = document.getElementById(id);
        if (!el) return;
        el.textContent = message || "";
        el.classList.toggle("error", !!isError);
        el.classList.toggle("success", !isError && !!message);
    }

    function setText(id: string, value: string): void {
        const el = document.getElementById(id);
        if (el) el.textContent = value;
    }

    function toggle(id: string, visible: boolean): void {
        const el = document.getElementById(id);
        if (!el) return;
        el.classList.toggle("lmx-hidden", !visible);
        el.toggleAttribute("hidden", !visible);
    }

    function messageOf(err: unknown): string {
        return hasStringProperty(err, "message") && err.message ? err.message : "Something went wrong.";
    }

    function capitalize(value: string): string {
        return value ? value.charAt(0).toUpperCase() + value.slice(1) : "";
    }

    function esc(value: unknown): string {
        return String(value ?? "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#39;");
    }

    function escAttr(value: unknown): string {
        return esc(value);
    }

    function safeStorageGet(key: string): string | null {
        try { return localStorage.getItem(key); } catch (_) { return null; }
    }

    function safeStorageSet(key: string, value: string): void {
        try { localStorage.setItem(key, value); } catch (_) {}
    }

    function safeStorageRemove(key: string): void {
        try { localStorage.removeItem(key); } catch (_) {}
    }
})();

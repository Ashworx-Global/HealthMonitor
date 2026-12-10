package app.healthmonitor.companion.data

import app.healthmonitor.companion.model.Tracking

data class ExerciseDef(val name: String, val muscle: String, val tracking: Tracking = Tracking.WEIGHT_REPS)

/** A starter list of common gym exercises; anything else can be added by name in the picker. */
object ExerciseLibrary {
    private val R = Tracking.REPS
    private val T = Tracking.DURATION
    val all: List<ExerciseDef> = listOf(
        ExerciseDef("Bench Press (Barbell)", "Chest"), ExerciseDef("Bench Press (Dumbbell)", "Chest"), ExerciseDef("Incline Bench Press (Barbell)", "Chest"),
        ExerciseDef("Incline Bench Press (Dumbbell)", "Chest"), ExerciseDef("Chest Fly (Machine)", "Chest"), ExerciseDef("Cable Crossover", "Chest"),
        ExerciseDef("Chest Press (Machine)", "Chest"), ExerciseDef("Push Up", "Chest", R), ExerciseDef("Chest Dip", "Chest", R),
        ExerciseDef("Deadlift (Barbell)", "Back"), ExerciseDef("Romanian Deadlift (Barbell)", "Hamstrings"), ExerciseDef("Bent Over Row (Barbell)", "Back"),
        ExerciseDef("Dumbbell Row", "Back"), ExerciseDef("Lat Pulldown (Cable)", "Back"), ExerciseDef("Seated Cable Row", "Back"),
        ExerciseDef("Pull Up", "Back", R), ExerciseDef("Chin Up", "Back", R), ExerciseDef("T-Bar Row", "Back"), ExerciseDef("Back Extension", "Lower back", R),
        ExerciseDef("Overhead Press (Barbell)", "Shoulders"), ExerciseDef("Shoulder Press (Dumbbell)", "Shoulders"), ExerciseDef("Shoulder Press (Machine)", "Shoulders"),
        ExerciseDef("Lateral Raise (Dumbbell)", "Shoulders"), ExerciseDef("Lateral Raise (Cable)", "Shoulders"), ExerciseDef("Rear Delt Fly (Machine)", "Shoulders"),
        ExerciseDef("Face Pull (Cable)", "Shoulders"), ExerciseDef("Shrug (Dumbbell)", "Traps"),
        ExerciseDef("Bicep Curl (Barbell)", "Biceps"), ExerciseDef("Bicep Curl (Dumbbell)", "Biceps"), ExerciseDef("Hammer Curl (Dumbbell)", "Biceps"),
        ExerciseDef("Preacher Curl (Machine)", "Biceps"), ExerciseDef("Bicep Curl (Cable)", "Biceps"),
        ExerciseDef("Triceps Pushdown (Cable)", "Triceps"), ExerciseDef("Overhead Triceps Extension (Cable)", "Triceps"), ExerciseDef("Skull Crusher (Barbell)", "Triceps"),
        ExerciseDef("Triceps Dip", "Triceps", R), ExerciseDef("Close Grip Bench Press", "Triceps"),
        ExerciseDef("Squat (Barbell)", "Quads"), ExerciseDef("Front Squat (Barbell)", "Quads"), ExerciseDef("Goblet Squat (Dumbbell)", "Quads"),
        ExerciseDef("Leg Press (Machine)", "Quads"), ExerciseDef("Leg Extension (Machine)", "Quads"), ExerciseDef("Bulgarian Split Squat (Dumbbell)", "Quads"),
        ExerciseDef("Lunge (Dumbbell)", "Quads"), ExerciseDef("Hack Squat (Machine)", "Quads"),
        ExerciseDef("Lying Leg Curl (Machine)", "Hamstrings"), ExerciseDef("Seated Leg Curl (Machine)", "Hamstrings"),
        ExerciseDef("Hip Thrust (Barbell)", "Glutes"), ExerciseDef("Glute Bridge", "Glutes", R), ExerciseDef("Hip Abduction (Machine)", "Glutes"),
        ExerciseDef("Standing Calf Raise (Machine)", "Calves"), ExerciseDef("Seated Calf Raise (Machine)", "Calves"),
        ExerciseDef("Plank", "Core", T), ExerciseDef("Side Plank", "Core", T), ExerciseDef("Crunch", "Core", R), ExerciseDef("Hanging Leg Raise", "Core", R),
        ExerciseDef("Cable Crunch", "Core"), ExerciseDef("Russian Twist", "Core", R), ExerciseDef("Ab Wheel Rollout", "Core", R),
        ExerciseDef("Kettlebell Swing", "Full body"), ExerciseDef("Farmer's Walk (Dumbbell)", "Full body", T), ExerciseDef("Burpee", "Full body", R),
        ExerciseDef("Rowing Machine", "Cardio", T), ExerciseDef("Treadmill", "Cardio", T), ExerciseDef("Stationary Bike", "Cardio", T), ExerciseDef("Jump Rope", "Cardio", T),
    )
    val muscles: List<String> get() = all.map { it.muscle }.distinct()
}

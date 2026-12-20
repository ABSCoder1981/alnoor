package com.alnoor.app.ui

import com.alnoor.app.ui.lessons.LessonsScreen
import com.alnoor.app.ui.lessons.LessonsViewModel
import android.net.Uri
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.heightIn
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import com.alnoor.app.AppContainer
import com.alnoor.app.BuildConfig
import com.alnoor.app.R
import com.alnoor.app.call.CallReason
import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.data.auth.AuthUser
import com.alnoor.app.ui.attendance.ClassAttendanceScreen
import com.alnoor.app.ui.attendance.LoaderViewModel
import com.alnoor.app.ui.attendance.SessionAttendanceScreen
import com.alnoor.app.ui.attendance.StudentAttendanceScreen
import com.alnoor.app.ui.auth.AuthViewModel
import com.alnoor.app.ui.auth.ChangePasswordScreen
import com.alnoor.app.ui.classes.ClassDetailScreen
import com.alnoor.app.ui.classes.ClassDetailViewModel
import com.alnoor.app.ui.classes.ClassEditScreen
import com.alnoor.app.ui.classes.ClassEditViewModel
import com.alnoor.app.ui.classes.ClassListScreen
import com.alnoor.app.ui.classroom.ClassroomScreen
import com.alnoor.app.ui.home.HomeScreen
import com.alnoor.app.ui.home.HomeViewModel
import com.alnoor.app.ui.poc.PocScreen
import com.alnoor.app.ui.students.StudentsScreen
import com.alnoor.app.ui.students.StudentsViewModel
import kotlinx.coroutines.launch

/** Signed-in navigation for both roles. Teacher-only screens are also enforced by the API. */
@Composable
fun AppNav(user: AuthUser, container: AppContainer, authViewModel: AuthViewModel) {
    val nav = rememberNavController()
    val api = container.api
    fun classroomRoute(sessionId: String, title: String) = "classroom/$sessionId?title=${Uri.encode(title)}"

    // Tapping the in-class notification brings the app back; return to the live class if one is running.
    val classroomState by container.classroom.state.collectAsStateWithLifecycle()
    LaunchedEffect(Unit) {
        val id = classroomState.sessionId
        if (container.classroom.isActive && id != null) nav.navigate(classroomRoute(id, classroomState.classTitle))
    }

    // Join on an incoming class call: straight into the classroom, also when the app was closed. Start class on a
    // student's reminder: starts it first; if that fails, the class page shows its Start button.
    val scope = rememberCoroutineScope()
    val joining by container.calls.joining.collectAsStateWithLifecycle()
    LaunchedEffect(joining) {
        val call = joining ?: return@LaunchedEffect
        container.calls.joinHandled()
        if (call.reason != CallReason.StartClass) {
            nav.navigate(classroomRoute(call.id, call.classTitle)) { popUpTo("home") }
        } else if (user.isTeacher) {
            // Not in this effect: joinHandled() restarts it, which would cancel the request.
            scope.launch {
                val route = try {
                    classroomRoute(api.require { startSession(call.id) }.id, call.classTitle)
                } catch (_: ApiException) {
                    "classes/${call.id}"
                }
                nav.navigate(route) { popUpTo("home") }
            }
        }
    }

    NavHost(navController = nav, startDestination = "home") {
        composable("home") {
            val vm: HomeViewModel = viewModel { HomeViewModel(api) }
            HomeScreen(
                user = user,
                viewModel = vm,
                onOpenClass = { nav.navigate("classes/$it") },
                onOpenClassroom = { id, title -> nav.navigate(classroomRoute(id, title)) },
                onNavigate = { nav.navigate(it) },
                onSignOut = {
                    container.classroom.leave()
                    authViewModel.logout()
                },
            )
        }
        composable("classes") {
            val vm: HomeViewModel = viewModel { HomeViewModel(api).also { it.load() } }
            val classes by vm.classes.collectAsStateWithLifecycle()
            ClassListScreen(classes, onRetry = { vm.load() }, onOpen = { nav.navigate("classes/$it") }, onNew = { nav.navigate("classes/new") }, onBack = { nav.popBackStack() })
        }
        composable("classes/new") {
            val vm: ClassEditViewModel = viewModel { ClassEditViewModel(api, null) }
            ClassEditScreen(vm, isNew = true, onSaved = { id -> nav.navigate("classes/$id") { popUpTo("classes/new") { inclusive = true } } }, onBack = { nav.popBackStack() })
        }
        composable("classes/{id}") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val vm: ClassDetailViewModel = viewModel(key = "class-$id") { ClassDetailViewModel(api, id, user.isTeacher) }
            LaunchedEffect(Unit) { vm.load() } // Fresh data when coming back from edit or a class.
            ClassDetailScreen(
                viewModel = vm,
                isTeacher = user.isTeacher,
                onEdit = { nav.navigate("classes/$it/edit") },
                onOpenClassroom = { sid, title -> nav.navigate(classroomRoute(sid, title)) },
                onAttendance = { nav.navigate("attendance/class/$it") },
                onBack = { nav.popBackStack() },
            )
        }
        composable("classes/{id}/edit") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val vm: ClassEditViewModel = viewModel(key = "edit-$id") { ClassEditViewModel(api, id) }
            ClassEditScreen(vm, isNew = false, onSaved = { nav.popBackStack() }, onBack = { nav.popBackStack() })
        }
        composable("students") {
            val vm: StudentsViewModel = viewModel { StudentsViewModel(api) }
            StudentsScreen(
                vm,
                appDownloadUrl = container.apiBaseUrl.trimEnd('/') + "/api/app/download",
                onLessons = { id, name -> nav.navigate("lessons/$id?name=${Uri.encode(name)}") },
                onAttendance = { id, name -> nav.navigate("attendance/student/$id?name=${Uri.encode(name)}") },
                onBack = { nav.popBackStack() },
            )
        }
        composable("classroom/{sessionId}?title={title}") { entry ->
            // Entered with the app's own button while the phone was still ringing for the class.
            LaunchedEffect(Unit) { container.calls.stop() }
            ClassroomScreen(
                manager = container.classroom,
                sessionId = entry.arguments?.getString("sessionId").orEmpty(),
                classTitle = entry.arguments?.getString("title").orEmpty(),
                onExit = { nav.popBackStack("home", inclusive = false) },
            )
        }
        // Attendance (PRD 11.2 screen 13). The API decides who may see what; these only open the screens.
        composable("attendance/session/{id}") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val vm: LoaderViewModel<com.alnoor.app.data.api.SessionAttendance> = viewModel(key = "att-s-$id") { LoaderViewModel { api.require { sessionAttendance(id) } } }
            SessionAttendanceScreen(vm, onBack = { nav.popBackStack() })
        }
        composable("attendance/class/{id}") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val vm: LoaderViewModel<com.alnoor.app.data.api.Paged<com.alnoor.app.data.api.ClassAttendanceItem>> =
                viewModel(key = "att-c-$id") { LoaderViewModel { api.require { classAttendance(id) } } }
            ClassAttendanceScreen(vm, onOpenSession = { nav.navigate("attendance/session/$it") }, onBack = { nav.popBackStack() })
        }
        composable("attendance/student/{id}?name={name}") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val name = entry.arguments?.getString("name").orEmpty()
            val vm: LoaderViewModel<com.alnoor.app.data.api.Paged<com.alnoor.app.data.api.StudentAttendanceItem>> =
                viewModel(key = "att-u-$id") { LoaderViewModel { api.require { studentAttendance(id) } } }
            StudentAttendanceScreen(vm, title = name.ifBlank { stringResource(R.string.attendance_my) }, onBack = { nav.popBackStack() })
        }
        composable("lessons/{id}?name={name}") { entry ->
            val id = entry.arguments?.getString("id").orEmpty()
            val vm: LessonsViewModel = viewModel(key = "lessons-$id") { LessonsViewModel(api, id) }
            LessonsScreen(vm, isTeacher = user.isTeacher, studentName = entry.arguments?.getString("name").orEmpty(), onBack = { nav.popBackStack() })
        }
        composable("account/password") {
            ChangePasswordScreen(authViewModel, onDone = {
                authViewModel.resetPasswordForm()
                nav.popBackStack()
            })
        }
        if (BuildConfig.DEBUG) {
            composable("dev/livekit") {
                Column {
                    TextButton(onClick = { nav.popBackStack() }, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.back)) }
                    PocScreen()
                }
            }
        }
    }
}
